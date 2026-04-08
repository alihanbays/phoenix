using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TwitterClone.Data;
using TwitterClone.Infrastructure;
using TwitterClone.Models;

namespace TwitterClone.Controllers;

[ApiController]
[Route("api/tweets")]
public sealed class TweetsController(
    AppDbContext dbContext,
    UserManager<User> userManager,
    ICurrentUserAccessor currentUserAccessor,
    IBackgroundJobDispatcher backgroundJobDispatcher,
    IFeedService feedService) : ControllerBase
{
    [HttpGet("public")]
    public async Task<ActionResult<CursorPage<TweetResponse>>> GetPublicFeed([FromQuery] int limit = 20, [FromQuery] string? cursor = null, CancellationToken cancellationToken = default)
    {
        var request = new CursorPaginationRequest { Limit = limit, Cursor = cursor };
        var page = await feedService.GetPublicFeedAsync(request, cancellationToken);
        return Ok(page);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<TweetResponse>> GetTweet(long id, CancellationToken cancellationToken)
    {
        var tweet = await dbContext.Tweets.AsNoTracking()
            .Include(existingTweet => existingTweet.User)
            .Where(existingTweet => existingTweet.Id == id)
            .Select(existingTweet => new TweetResponse(
                existingTweet.Id,
                existingTweet.Content,
                existingTweet.CreatedAt,
                existingTweet.UpdatedAt,
                existingTweet.User.UserName ?? string.Empty,
                string.IsNullOrWhiteSpace(existingTweet.User.DisplayName)
                    ? existingTweet.User.UserName ?? string.Empty
                    : existingTweet.User.DisplayName))
            .SingleOrDefaultAsync(cancellationToken);

        return tweet is null ? NotFound() : Ok(tweet);
    }

    [HttpPost]
    [Authorize]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<TweetResponse>> Create(CreateTweetRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(currentUserAccessor.GetRequiredUserId());
        if (user is null)
        {
            return NotFound();
        }

        var tweet = new Tweet
        {
            UserId = user.Id,
            Content = request.Content.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        dbContext.Tweets.Add(tweet);
        await dbContext.SaveChangesAsync(cancellationToken);

        await backgroundJobDispatcher.EnqueueAsync(
            BackgroundJobType.TimelineFanout,
            new TimelineFanoutJobPayload(tweet.Id, user.Id),
            cancellationToken: cancellationToken);

        await feedService.InvalidatePublicFeedAsync(cancellationToken);
        await feedService.InvalidateUserTimelineAsync(user.UserName ?? string.Empty, cancellationToken);
        await feedService.InvalidateUserProfileAsync(user.UserName ?? string.Empty, cancellationToken);

        var response = new TweetResponse(tweet.Id, tweet.Content, tweet.CreatedAt, tweet.UpdatedAt, user.UserName ?? string.Empty, user.DisplayName);
        return CreatedAtAction(nameof(GetTweet), new { id = tweet.Id }, response);
    }

    [HttpPut("{id:long}")]
    [Authorize]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<TweetResponse>> Update(long id, UpdateTweetRequest request, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserAccessor.GetRequiredUserId();
        var tweet = await dbContext.Tweets.Include(existingTweet => existingTweet.User).SingleOrDefaultAsync(existingTweet => existingTweet.Id == id, cancellationToken);
        if (tweet is null)
        {
            return NotFound();
        }

        if (tweet.UserId != currentUserId)
        {
            return Forbid();
        }

        tweet.Content = request.Content.Trim();
        tweet.UpdatedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        await InvalidateAuthorScopedCachesAsync(tweet.UserId, tweet.User.UserName ?? string.Empty, cancellationToken);
        return Ok(new TweetResponse(tweet.Id, tweet.Content, tweet.CreatedAt, tweet.UpdatedAt, tweet.User.UserName ?? string.Empty, tweet.User.DisplayName));
    }

    [HttpDelete("{id:long}")]
    [Authorize]
    [EnableRateLimiting("write")]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserAccessor.GetRequiredUserId();
        var tweet = await dbContext.Tweets.Include(existingTweet => existingTweet.User).SingleOrDefaultAsync(existingTweet => existingTweet.Id == id, cancellationToken);
        if (tweet is null)
        {
            return NotFound();
        }

        if (tweet.UserId != currentUserId)
        {
            return Forbid();
        }

        await dbContext.TimelineEntries.Where(entry => entry.TweetId == id).ExecuteDeleteAsync(cancellationToken);
        await dbContext.Notifications.Where(notification => notification.TweetId == id).ExecuteDeleteAsync(cancellationToken);
        dbContext.Tweets.Remove(tweet);
        await dbContext.SaveChangesAsync(cancellationToken);

        await InvalidateAuthorScopedCachesAsync(currentUserId, tweet.User.UserName ?? string.Empty, cancellationToken);
        return NoContent();
    }

    private async Task InvalidateAuthorScopedCachesAsync(string authorUserId, string username, CancellationToken cancellationToken)
    {
        var affectedUserIds = await dbContext.Follows
            .Where(follow => follow.FolloweeId == authorUserId)
            .Select(follow => follow.FollowerId)
            .ToListAsync(cancellationToken);

        await feedService.InvalidatePublicFeedAsync(cancellationToken);
        await feedService.InvalidateUserTimelineAsync(username, cancellationToken);
        await feedService.InvalidateUserProfileAsync(username, cancellationToken);
        await feedService.InvalidateHomeFeedsAsync(affectedUserIds.Append(authorUserId), cancellationToken);
    }
}
