using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Tests;

public sealed class SocialPlatformIntegrationTests
{
    [Fact]
    public async Task RegisterRefreshAndRevokeFlow_WorksEndToEnd()
    {
        using var factory = new SocialPlatformFactory();
        using var client = CreateClient(factory, "auth-flow");

        var registered = await RegisterAsync(client, "alice", "Pass123$");

        var refreshedResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequestDto(registered.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshedResponse.StatusCode);

        var refreshed = await refreshedResponse.Content.ReadFromJsonAsync<AuthResponseDto>();
        Assert.NotNull(refreshed);
        Assert.NotEqual(registered.RefreshToken, refreshed!.RefreshToken);

        using var authenticatedClient = CreateAuthenticatedClient(factory, refreshed.AccessToken, "auth-flow-user");
        var revokeResponse = await authenticatedClient.PostAsJsonAsync("/api/auth/revoke", new RefreshRequestDto(refreshed.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, revokeResponse.StatusCode);

        var rejectedRefresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequestDto(refreshed.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, rejectedRefresh.StatusCode);
    }

    [Fact]
    public async Task FollowAndTweetCreation_FanoutPopulatesHomeFeedAndNotifications()
    {
        using var factory = new SocialPlatformFactory();

        using var aliceClient = CreateClient(factory, "alice-register");
        using var bobClient = CreateClient(factory, "bob-register");

        var alice = await RegisterAsync(aliceClient, "alice", "Pass123$");
        var bob = await RegisterAsync(bobClient, "bob", "Pass123$");

        using var aliceAuthClient = CreateAuthenticatedClient(factory, alice.AccessToken, "alice-authed");
        using var bobAuthClient = CreateAuthenticatedClient(factory, bob.AccessToken, "bob-authed");

        var followResponse = await bobAuthClient.PostAsync("/api/users/alice/follow", content: null);
        Assert.Equal(HttpStatusCode.Accepted, followResponse.StatusCode);

        var tweetResponse = await aliceAuthClient.PostAsJsonAsync("/api/tweets", new CreateTweetRequestDto("Background fanout jobs keep the hot path on reads."));
        Assert.Equal(HttpStatusCode.Created, tweetResponse.StatusCode);

        await EventuallyAsync(async () =>
        {
            var homeFeed = await bobAuthClient.GetFromJsonAsync<FeedPageDto>("/api/feed/home?limit=20");
            return homeFeed?.Items.Any(tweet => tweet.Content.Contains("fanout jobs", StringComparison.OrdinalIgnoreCase)) == true;
        });

        var notifications = await aliceAuthClient.GetFromJsonAsync<NotificationPageDto>("/api/notifications?limit=20");
        Assert.NotNull(notifications);
        Assert.Contains(notifications!.Items, notification => notification.Type == "follow" && notification.ActorUsername == "bob");
    }

    [Fact]
    public async Task PublicFeed_UsesCursorPaginationWithoutDuplicateTweets()
    {
        using var factory = new SocialPlatformFactory();
        using var client = CreateClient(factory, "public-feed");
        var auth = await RegisterAsync(client, "author", "Pass123$");
        using var authenticatedClient = CreateAuthenticatedClient(factory, auth.AccessToken, "public-feed-author");

        for (var index = 0; index < 4; index++)
        {
            var createResponse = await authenticatedClient.PostAsJsonAsync("/api/tweets", new CreateTweetRequestDto($"post-{index}"));
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        }

        await EventuallyAsync(async () =>
        {
            var feed = await client.GetFromJsonAsync<FeedPageDto>("/api/tweets/public?limit=2");
            return feed?.Items.Count >= 2;
        });

        var firstPage = await client.GetFromJsonAsync<FeedPageDto>("/api/tweets/public?limit=2");
        Assert.NotNull(firstPage);
        Assert.Equal(2, firstPage!.Items.Count);
        Assert.False(string.IsNullOrWhiteSpace(firstPage.NextCursor));

        var secondPage = await client.GetFromJsonAsync<FeedPageDto>($"/api/tweets/public?limit=2&cursor={Uri.EscapeDataString(firstPage.NextCursor!)}");
        Assert.NotNull(secondPage);
        Assert.Equal(2, secondPage!.Items.Count);
        Assert.DoesNotContain(secondPage.Items.Select(tweet => tweet.Id), id => firstPage.Items.Any(first => first.Id == id));
    }

    [Fact]
    public async Task AuthEndpoints_AreRateLimited()
    {
        using var factory = new SocialPlatformFactory();
        using var client = CreateClient(factory, "rate-limit");

        HttpResponseMessage? lastResponse = null;
        for (var attempt = 0; attempt < 9; attempt++)
        {
            lastResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("ghost", "wrong"));
        }

        Assert.NotNull(lastResponse);
        Assert.Equal((HttpStatusCode)429, lastResponse!.StatusCode);
    }

    private static HttpClient CreateClient(SocialPlatformFactory factory, string clientId)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
        client.DefaultRequestHeaders.Add("X-Client-Id", clientId);
        return client;
    }

    private static HttpClient CreateAuthenticatedClient(SocialPlatformFactory factory, string accessToken, string clientId)
    {
        var client = CreateClient(factory, clientId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static async Task<AuthResponseDto> RegisterAsync(HttpClient client, string username, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequestDto(username, password, username, $"{username} bio"));
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AuthResponseDto>() ?? throw new InvalidOperationException("Registration response was empty.");
    }

    private static async Task EventuallyAsync(Func<Task<bool>> assertion, int attempts = 10, int delayMilliseconds = 300)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            if (await assertion())
            {
                return;
            }

            await Task.Delay(delayMilliseconds);
        }

        Assert.True(false, "Timed out waiting for the asynchronous condition to pass.");
    }

    private sealed record RegisterRequestDto(string Username, string Password, string DisplayName, string Bio);

    private sealed record LoginRequestDto(string Username, string Password);

    private sealed record RefreshRequestDto(string RefreshToken);

    private sealed record CreateTweetRequestDto(string Content);

    private sealed record AuthResponseDto(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, UserSummaryDto User);

    private sealed record UserSummaryDto(string Username, string DisplayName, string? Bio, DateTime JoinedAt, int FollowersCount, int FollowingCount, int TweetsCount);

    private sealed record FeedPageDto(IReadOnlyList<TweetDto> Items, string? NextCursor, bool HasMore);

    private sealed record TweetDto(long Id, string Content, DateTime CreatedAt, DateTime? UpdatedAt, string Username, string DisplayName);

    private sealed record NotificationPageDto(IReadOnlyList<NotificationDto> Items, string? NextCursor, bool HasMore);

    private sealed record NotificationDto(long Id, string Type, string Message, bool IsRead, DateTime CreatedAt, string ActorUsername, string ActorDisplayName, long? TweetId);
}
