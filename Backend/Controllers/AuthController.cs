using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TwitterClone.Infrastructure;
using TwitterClone.Models;

namespace TwitterClone.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    UserManager<User> userManager,
    IJwtTokenService tokenService,
    ICurrentUserAccessor currentUserAccessor,
    IFeedService feedService) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var existingUser = await userManager.FindByNameAsync(request.Username);
        if (existingUser is not null)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Username already taken",
                Detail = $"The username '{request.Username}' is unavailable."
            });
        }

        var user = new User
        {
            UserName = request.Username.Trim(),
            Email = $"{request.Username.Trim().ToLowerInvariant()}@example.com",
            DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? request.Username.Trim() : request.DisplayName.Trim(),
            Bio = string.IsNullOrWhiteSpace(request.Bio) ? null : request.Bio.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(
                result.Errors.GroupBy(error => error.Code)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray())));
        }

        var authResponse = await tokenService.CreateTokenPairAsync(
            user,
            Request.Headers.UserAgent.ToString(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        return StatusCode(StatusCodes.Status201Created, authResponse);
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByNameAsync(request.Username);
        if (user is null || !await userManager.CheckPasswordAsync(user, request.Password))
        {
            return Unauthorized(new ProblemDetails
            {
                Title = "Invalid credentials",
                Detail = "The username or password was incorrect."
            });
        }

        var authResponse = await tokenService.CreateTokenPairAsync(
            user,
            Request.Headers.UserAgent.ToString(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        return Ok(authResponse);
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken cancellationToken)
    {
        var refreshedTokens = await tokenService.RefreshAsync(
            request.RefreshToken,
            Request.Headers.UserAgent.ToString(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (refreshedTokens is null)
        {
            return Unauthorized(new ProblemDetails
            {
                Title = "Refresh token rejected",
                Detail = "The refresh token is invalid, expired, or has already been rotated."
            });
        }

        return Ok(refreshedTokens);
    }

    [HttpPost("revoke")]
    [Authorize]
    public async Task<IActionResult> Revoke(RevokeRefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var revoked = await tokenService.RevokeAsync(currentUserAccessor.GetRequiredUserId(), request.RefreshToken, cancellationToken);
        return revoked ? NoContent() : NotFound();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserSummaryResponse>> Me(CancellationToken cancellationToken)
    {
        var profile = await feedService.GetUserProfileAsync(currentUserAccessor.GetRequiredUsername(), cancellationToken);
        return profile is null ? NotFound() : Ok(profile);
    }
}
