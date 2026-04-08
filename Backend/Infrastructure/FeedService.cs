using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using TwitterClone.Data;
using TwitterClone.Models;

namespace TwitterClone.Infrastructure;

public interface IFeedService
{
    Task<CursorPage<TweetResponse>> GetPublicFeedAsync(CursorPaginationRequest request, CancellationToken cancellationToken = default);

    Task<CursorPage<TweetResponse>> GetHomeFeedAsync(string userId, CursorPaginationRequest request, CancellationToken cancellationToken = default);

    Task<CursorPage<TweetResponse>> GetUserTimelineAsync(string username, CursorPaginationRequest request, CancellationToken cancellationToken = default);

    Task<CursorPage<NotificationResponse>> GetNotificationsAsync(string userId, CursorPaginationRequest request, CancellationToken cancellationToken = default);

    Task<UserSummaryResponse?> GetUserProfileAsync(string username, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserSummaryResponse>> GetDiscoverUsersAsync(int limit, CancellationToken cancellationToken = default);

    Task InvalidateUserProfileAsync(string username, CancellationToken cancellationToken = default);

    Task InvalidateUserTimelineAsync(string username, CancellationToken cancellationToken = default);

    Task InvalidatePublicFeedAsync(CancellationToken cancellationToken = default);

    Task InvalidateHomeFeedsAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default);
}

public sealed class FeedService(
    AppDbContext dbContext,
    IJsonCache cache) : IFeedService
{
    private static readonly TimeSpan FeedCacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ProfileCacheTtl = TimeSpan.FromMinutes(5);
    private const int DefaultCacheableLimit = 20;

    public async Task<CursorPage<TweetResponse>> GetPublicFeedAsync(CursorPaginationRequest request, CancellationToken cancellationToken = default)
    {
        var limit = NormalizeLimit(request.Limit);
        var canUseCache = string.IsNullOrWhiteSpace(request.Cursor) && limit == DefaultCacheableLimit;
        if (canUseCache)
        {
            var cached = await cache.GetAsync<CursorPage<TweetResponse>>(CacheKeys.PublicFeed(), cancellationToken);
            if (cached is not null)
            {
                return cached;
            }
        }

        var query = dbContext.Tweets.AsNoTracking()
            .Include(tweet => tweet.User)
            .OrderByDescending(tweet => tweet.Id)
            .AsQueryable();

        ApplyTweetCursor(request.Cursor, ref query);
        var items = await query.Take(limit + 1).ToListAsync(cancellationToken);
        var page = BuildTweetPage(items, limit);

        if (canUseCache)
        {
            await cache.SetAsync(CacheKeys.PublicFeed(), page, FeedCacheTtl, cancellationToken);
        }

        return page;
    }

    public async Task<CursorPage<TweetResponse>> GetHomeFeedAsync(string userId, CursorPaginationRequest request, CancellationToken cancellationToken = default)
    {
        var limit = NormalizeLimit(request.Limit);
        var canUseCache = string.IsNullOrWhiteSpace(request.Cursor) && limit == DefaultCacheableLimit;
        var cacheKey = CacheKeys.HomeFeed(userId);

        if (canUseCache)
        {
            var cached = await cache.GetAsync<CursorPage<TweetResponse>>(cacheKey, cancellationToken);
            if (cached is not null)
            {
                return cached;
            }
        }

        var query = dbContext.TimelineEntries.AsNoTracking()
            .Where(entry => entry.OwnerUserId == userId)
            .Include(entry => entry.Tweet)
            .ThenInclude(tweet => tweet.User)
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .AsQueryable();

        if (TryDecodeCompositeCursor(request.Cursor, out var cursor))
        {
            query = query.Where(entry => entry.CreatedAt < cursor.CreatedAt
                || (entry.CreatedAt == cursor.CreatedAt && entry.Id < cursor.Id));
        }

        var entries = await query.Take(limit + 1).ToListAsync(cancellationToken);
        var page = BuildTimelinePage(entries, limit);

        if (canUseCache)
        {
            await cache.SetAsync(cacheKey, page, FeedCacheTtl, cancellationToken);
        }

        return page;
    }

    public async Task<CursorPage<TweetResponse>> GetUserTimelineAsync(string username, CursorPaginationRequest request, CancellationToken cancellationToken = default)
    {
        var limit = NormalizeLimit(request.Limit);
        var canUseCache = string.IsNullOrWhiteSpace(request.Cursor) && limit == DefaultCacheableLimit;
        var cacheKey = CacheKeys.UserTimeline(username);

        if (canUseCache)
        {
            var cached = await cache.GetAsync<CursorPage<TweetResponse>>(cacheKey, cancellationToken);
            if (cached is not null)
            {
                return cached;
            }
        }

        var query = dbContext.Tweets.AsNoTracking()
            .Include(tweet => tweet.User)
            .Where(tweet => tweet.User.UserName == username)
            .OrderByDescending(tweet => tweet.Id)
            .AsQueryable();

        ApplyTweetCursor(request.Cursor, ref query);
        var items = await query.Take(limit + 1).ToListAsync(cancellationToken);
        var page = BuildTweetPage(items, limit);

        if (canUseCache)
        {
            await cache.SetAsync(cacheKey, page, FeedCacheTtl, cancellationToken);
        }

        return page;
    }

    public async Task<CursorPage<NotificationResponse>> GetNotificationsAsync(string userId, CursorPaginationRequest request, CancellationToken cancellationToken = default)
    {
        var limit = NormalizeLimit(request.Limit);
        var query = dbContext.Notifications.AsNoTracking()
            .Where(notification => notification.UserId == userId)
            .Include(notification => notification.ActorUser)
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .AsQueryable();

        if (TryDecodeCompositeCursor(request.Cursor, out var cursor))
        {
            query = query.Where(notification => notification.CreatedAt < cursor.CreatedAt
                || (notification.CreatedAt == cursor.CreatedAt && notification.Id < cursor.Id));
        }

        var items = await query.Take(limit + 1).ToListAsync(cancellationToken);
        var hasMore = items.Count > limit;
        var pageItems = items.Take(limit)
            .Select(notification => new NotificationResponse(
                notification.Id,
                notification.Type,
                notification.Message,
                notification.IsRead,
                notification.CreatedAt,
                notification.ActorUser.UserName ?? string.Empty,
                string.IsNullOrWhiteSpace(notification.ActorUser.DisplayName)
                    ? notification.ActorUser.UserName ?? string.Empty
                    : notification.ActorUser.DisplayName,
                notification.TweetId))
            .ToList();

        var nextCursor = hasMore ? EncodeCompositeCursor(items[limit - 1].CreatedAt, items[limit - 1].Id) : null;
        return new CursorPage<NotificationResponse>(pageItems, nextCursor, hasMore);
    }

    public async Task<UserSummaryResponse?> GetUserProfileAsync(string username, CancellationToken cancellationToken = default)
    {
        var cacheKey = CacheKeys.UserProfile(username);
        var cached = await cache.GetAsync<UserSummaryResponse>(cacheKey, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var profile = await dbContext.Users.AsNoTracking()
            .Where(user => user.UserName == username)
            .Select(user => new UserSummaryResponse(
                user.UserName ?? string.Empty,
                string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName ?? string.Empty : user.DisplayName,
                user.Bio,
                user.CreatedAt,
                dbContext.Follows.Count(follow => follow.FolloweeId == user.Id),
                dbContext.Follows.Count(follow => follow.FollowerId == user.Id),
                dbContext.Tweets.Count(tweet => tweet.UserId == user.Id)))
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is not null)
        {
            await cache.SetAsync(cacheKey, profile, ProfileCacheTtl, cancellationToken);
        }

        return profile;
    }

    public async Task<IReadOnlyList<UserSummaryResponse>> GetDiscoverUsersAsync(int limit, CancellationToken cancellationToken = default)
    {
        var normalizedLimit = Math.Clamp(limit, 1, 12);
        return await dbContext.Users.AsNoTracking()
            .OrderByDescending(user => user.CreatedAt)
            .Take(normalizedLimit)
            .Select(user => new UserSummaryResponse(
                user.UserName ?? string.Empty,
                string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName ?? string.Empty : user.DisplayName,
                user.Bio,
                user.CreatedAt,
                dbContext.Follows.Count(follow => follow.FolloweeId == user.Id),
                dbContext.Follows.Count(follow => follow.FollowerId == user.Id),
                dbContext.Tweets.Count(tweet => tweet.UserId == user.Id)))
            .ToListAsync(cancellationToken);
    }

    public Task InvalidateUserProfileAsync(string username, CancellationToken cancellationToken = default)
        => cache.RemoveAsync(CacheKeys.UserProfile(username), cancellationToken);

    public Task InvalidateUserTimelineAsync(string username, CancellationToken cancellationToken = default)
        => cache.RemoveAsync(CacheKeys.UserTimeline(username), cancellationToken);

    public Task InvalidatePublicFeedAsync(CancellationToken cancellationToken = default)
        => cache.RemoveAsync(CacheKeys.PublicFeed(), cancellationToken);

    public async Task InvalidateHomeFeedsAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default)
    {
        foreach (var userId in userIds.Distinct(StringComparer.Ordinal))
        {
            await cache.RemoveAsync(CacheKeys.HomeFeed(userId), cancellationToken);
        }
    }

    private static int NormalizeLimit(int limit) => Math.Clamp(limit, 1, 100);

    private static void ApplyTweetCursor(string? encodedCursor, ref IQueryable<Tweet> query)
    {
        if (!TryDecodeIdCursor(encodedCursor, out var cursorId))
        {
            return;
        }

        query = query.Where(tweet => tweet.Id < cursorId);
    }

    private static CursorPage<TweetResponse> BuildTweetPage(IReadOnlyList<Tweet> items, int limit)
    {
        var hasMore = items.Count > limit;
        var pageItems = items.Take(limit)
            .Select(tweet => new TweetResponse(
                tweet.Id,
                tweet.Content,
                tweet.CreatedAt,
                tweet.UpdatedAt,
                tweet.User.UserName ?? string.Empty,
                string.IsNullOrWhiteSpace(tweet.User.DisplayName) ? tweet.User.UserName ?? string.Empty : tweet.User.DisplayName))
            .ToList();

        var nextCursor = hasMore ? EncodeIdCursor(items[limit - 1].Id) : null;
        return new CursorPage<TweetResponse>(pageItems, nextCursor, hasMore);
    }

    private static CursorPage<TweetResponse> BuildTimelinePage(IReadOnlyList<TimelineEntry> items, int limit)
    {
        var hasMore = items.Count > limit;
        var pageItems = items.Take(limit)
            .Select(entry => new TweetResponse(
                entry.Tweet.Id,
                entry.Tweet.Content,
                entry.Tweet.CreatedAt,
                entry.Tweet.UpdatedAt,
                entry.Tweet.User.UserName ?? string.Empty,
                string.IsNullOrWhiteSpace(entry.Tweet.User.DisplayName) ? entry.Tweet.User.UserName ?? string.Empty : entry.Tweet.User.DisplayName))
            .ToList();

        var nextCursor = hasMore ? EncodeCompositeCursor(items[limit - 1].CreatedAt, items[limit - 1].Id) : null;
        return new CursorPage<TweetResponse>(pageItems, nextCursor, hasMore);
    }

    private static string EncodeIdCursor(long id)
        => WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(id.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private static bool TryDecodeIdCursor(string? encodedCursor, out long cursorId)
    {
        cursorId = default;
        if (string.IsNullOrWhiteSpace(encodedCursor))
        {
            return false;
        }

        try
        {
            var payload = System.Text.Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encodedCursor));
            return long.TryParse(payload, System.Globalization.CultureInfo.InvariantCulture, out cursorId);
        }
        catch
        {
            return false;
        }
    }

    private static string EncodeCompositeCursor(DateTime createdAt, long id)
    {
        var payload = $"{createdAt.ToUniversalTime().Ticks}:{id}";
        return WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(payload));
    }

    private static bool TryDecodeCompositeCursor(string? encodedCursor, out (DateTime CreatedAt, long Id) cursor)
    {
        cursor = default;
        if (string.IsNullOrWhiteSpace(encodedCursor))
        {
            return false;
        }

        try
        {
            var payload = System.Text.Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encodedCursor));
            var parts = payload.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !long.TryParse(parts[0], out var ticks)
                || !long.TryParse(parts[1], out var id))
            {
                return false;
            }

            cursor = (new DateTime(ticks, DateTimeKind.Utc), id);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
