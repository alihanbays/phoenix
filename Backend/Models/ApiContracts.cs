using System.ComponentModel.DataAnnotations;

namespace TwitterClone.Models;

public sealed class RegisterRequest
{
    [Required]
    [StringLength(32, MinimumLength = 3)]
    public string Username { get; init; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public string Password { get; init; } = string.Empty;

    [StringLength(80)]
    public string? DisplayName { get; init; }

    [StringLength(280)]
    public string? Bio { get; init; }
}

public sealed class LoginRequest
{
    [Required]
    public string Username { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;
}

public sealed class RefreshRequest
{
    [Required]
    public string RefreshToken { get; init; } = string.Empty;
}

public sealed class RevokeRefreshTokenRequest
{
    [Required]
    public string RefreshToken { get; init; } = string.Empty;
}

public sealed class UpdateProfileRequest
{
    [StringLength(80)]
    public string? DisplayName { get; init; }

    [StringLength(280)]
    public string? Bio { get; init; }
}

public sealed class CreateTweetRequest
{
    [Required]
    [StringLength(280, MinimumLength = 1)]
    public string Content { get; init; } = string.Empty;
}

public sealed class UpdateTweetRequest
{
    [Required]
    [StringLength(280, MinimumLength = 1)]
    public string Content { get; init; } = string.Empty;
}

public sealed class CursorPaginationRequest
{
    [Range(1, 100)]
    public int Limit { get; init; } = 20;

    public string? Cursor { get; init; }
}

public sealed record UserSummaryResponse(
    string Username,
    string DisplayName,
    string? Bio,
    DateTime JoinedAt,
    int FollowersCount,
    int FollowingCount,
    int TweetsCount);

public sealed record TweetResponse(
    long Id,
    string Content,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string Username,
    string DisplayName);

public sealed record NotificationResponse(
    long Id,
    string Type,
    string Message,
    bool IsRead,
    DateTime CreatedAt,
    string ActorUsername,
    string ActorDisplayName,
    long? TweetId);

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    UserSummaryResponse User);

public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor, bool HasMore);

public sealed record TimelineFanoutJobPayload(long TweetId, string AuthorUserId);

public sealed record TimelineBackfillJobPayload(string FollowerUserId, string FolloweeUserId);
