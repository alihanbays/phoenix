using System.Net.Http.Json;

namespace Frontend.Services;

public sealed class ApiOptions
{
    public const string SectionName = "Api";

    public string BaseUrl { get; init; } = "https://localhost:5131/";
}

public sealed class SocialApiClient(HttpClient httpClient, ILogger<SocialApiClient> logger)
{
    public async Task<FeedPage> GetPublicFeedAsync(string? cursor = null, CancellationToken cancellationToken = default)
    {
        var route = string.IsNullOrWhiteSpace(cursor)
            ? "api/tweets/public?limit=20"
            : $"api/tweets/public?limit=20&cursor={Uri.EscapeDataString(cursor)}";

        return await GetAsync<FeedPage>(route, cancellationToken) ?? FeedPage.Empty;
    }

    public async Task<IReadOnlyList<UserCard>> GetDiscoverUsersAsync(int limit = 6, CancellationToken cancellationToken = default)
    {
        return await GetAsync<List<UserCard>>($"api/users/discover?limit={Math.Clamp(limit, 1, 12)}", cancellationToken) ?? [];
    }

    public string SwaggerUrl => new Uri(httpClient.BaseAddress!, "swagger").ToString();

    public string HealthUrl => new Uri(httpClient.BaseAddress!, "health").ToString();

    private async Task<T?> GetAsync<T>(string route, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClient.GetFromJsonAsync<T>(route, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Frontend API request for {Route} failed.", route);
            return default;
        }
    }
}

public sealed record FeedPage(IReadOnlyList<TweetCard> Items, string? NextCursor, bool HasMore)
{
    public static readonly FeedPage Empty = new([], null, false);
}

public sealed record TweetCard(
    long Id,
    string Content,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string Username,
    string DisplayName);

public sealed record UserCard(
    string Username,
    string DisplayName,
    string? Bio,
    DateTime JoinedAt,
    int FollowersCount,
    int FollowingCount,
    int TweetsCount);
