using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TwitterClone.Data;
using TwitterClone.Infrastructure;
using TwitterClone.Models;

namespace TwitterClone.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(
    AppDbContext dbContext,
    ICurrentUserAccessor currentUserAccessor,
    IFeedService feedService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CursorPage<NotificationResponse>>> Get([FromQuery] int limit = 20, [FromQuery] string? cursor = null, CancellationToken cancellationToken = default)
    {
        var request = new CursorPaginationRequest { Limit = limit, Cursor = cursor };
        var page = await feedService.GetNotificationsAsync(currentUserAccessor.GetRequiredUserId(), request, cancellationToken);
        return Ok(page);
    }

    [HttpPost("{id:long}/read")]
    [EnableRateLimiting("write")]
    public async Task<IActionResult> MarkRead(long id, CancellationToken cancellationToken)
    {
        var currentUserId = currentUserAccessor.GetRequiredUserId();
        var updated = await dbContext.Notifications
            .Where(notification => notification.Id == id && notification.UserId == currentUserId)
            .ExecuteUpdateAsync(updates => updates.SetProperty(notification => notification.IsRead, true), cancellationToken);

        return updated == 0 ? NotFound() : NoContent();
    }
}
