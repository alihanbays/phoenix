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
[Route("api/users")]
public sealed class UsersController(
    AppDbContext dbContext,
    UserManager<User> userManager,
    ICurrentUserAccessor currentUserAccessor,
    IFeedService feedService,
    IBackgroundJobDispatcher backgroundJobDispatcher) : ControllerBase
{
    [HttpGet("discover")]
    public async Task<ActionResult<IReadOnlyList<UserSummaryResponse>>> Discover([FromQuery] int limit = 6, CancellationToken cancellationToken = default)
    {
        var users = await feedService.GetDiscoverUsersAsync(limit, cancellationToken);
        return Ok(users);
    }

    [HttpGet("{username}")]
    public async Task<ActionResult<UserSummaryResponse>> GetProfile(string username, CancellationToken cancellationToken)
    {
        var profile = await feedService.GetUserProfileAsync(username, cancellationToken);
        return profile is null ? NotFound() : Ok(profile);
    }

    [HttpPut("me")]
    [Authorize]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<UserSummaryResponse>> UpdateProfile(UpdateProfileRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByNameAsync(currentUserAccessor.GetRequiredUsername());
        if (user is null)
        {
            return NotFound();
        }

        user.DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? user.DisplayName : request.DisplayName.Trim();
        user.Bio = request.Bio?.Trim();
        await userManager.UpdateAsync(user);

        await feedService.InvalidateUserProfileAsync(user.UserName ?? string.Empty, cancellationToken);
        var profile = await feedService.GetUserProfileAsync(user.UserName ?? string.Empty, cancellationToken);
        return profile is null ? NotFound() : Ok(profile);
    }

    [HttpPost("{username}/follow")]
    [Authorize]
    [EnableRateLimiting("write")]
    public async Task<IActionResult> Follow(string username, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserAccessor.GetRequiredUserId();
        var targetUser = await userManager.FindByNameAsync(username);
        if (targetUser is null)
        {
            return NotFound();
        }

        if (targetUser.Id == currentUserId)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid follow",
                Detail = "Users cannot follow themselves."
            });
        }

        var exists = await dbContext.Follows.AnyAsync(
            follow => follow.FollowerId == currentUserId && follow.FolloweeId == targetUser.Id,
            cancellationToken);

        if (exists)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Already following",
                Detail = $"You already follow {username}."
            });
        }

        var actorUser = await userManager.FindByIdAsync(currentUserId) ?? throw new InvalidOperationException("The authenticated user no longer exists.");
        dbContext.Follows.Add(new Follow
        {
            FollowerId = currentUserId,
            FolloweeId = targetUser.Id,
            CreatedAt = DateTime.UtcNow
        });

        dbContext.Notifications.Add(new Notification
        {
            UserId = targetUser.Id,
            ActorUserId = currentUserId,
            Type = "follow",
            Message = $"{actorUser.DisplayName} followed you.",
            CreatedAt = DateTime.UtcNow
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        await backgroundJobDispatcher.EnqueueAsync(
            BackgroundJobType.TimelineBackfill,
            new TimelineBackfillJobPayload(currentUserId, targetUser.Id),
            cancellationToken: cancellationToken);

        await feedService.InvalidateUserProfileAsync(actorUser.UserName ?? string.Empty, cancellationToken);
        await feedService.InvalidateUserProfileAsync(targetUser.UserName ?? string.Empty, cancellationToken);
        return Accepted(new { message = $"Started timeline backfill for {username}." });
    }

    [HttpDelete("{username}/follow")]
    [Authorize]
    [EnableRateLimiting("write")]
    public async Task<IActionResult> Unfollow(string username, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserAccessor.GetRequiredUserId();
        var targetUser = await userManager.FindByNameAsync(username);
        if (targetUser is null)
        {
            return NotFound();
        }

        var deleted = await dbContext.Follows
            .Where(follow => follow.FollowerId == currentUserId && follow.FolloweeId == targetUser.Id)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted == 0)
        {
            return NotFound();
        }

        await dbContext.TimelineEntries
            .Where(entry => entry.OwnerUserId == currentUserId && entry.ActorUserId == targetUser.Id)
            .ExecuteDeleteAsync(cancellationToken);

        await feedService.InvalidateHomeFeedsAsync([currentUserId], cancellationToken);
        await feedService.InvalidateUserProfileAsync(currentUserAccessor.GetRequiredUsername(), cancellationToken);
        await feedService.InvalidateUserProfileAsync(targetUser.UserName ?? string.Empty, cancellationToken);
        return NoContent();
    }
}
