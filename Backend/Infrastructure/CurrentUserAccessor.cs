using System.Security.Claims;

namespace TwitterClone.Infrastructure;

public interface ICurrentUserAccessor
{
    string? UserId { get; }

    string? Username { get; }

    string GetRequiredUserId();

    string GetRequiredUsername();
}

public sealed class CurrentUserAccessor(IHttpContextAccessor httpContextAccessor) : ICurrentUserAccessor
{
    public string? UserId => httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);

    public string? Username => httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.Name);

    public string GetRequiredUserId() => UserId ?? throw new InvalidOperationException("Authenticated user id was missing from the request.");

    public string GetRequiredUsername() => Username ?? throw new InvalidOperationException("Authenticated username was missing from the request.");
}
