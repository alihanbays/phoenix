using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TwitterClone.Infrastructure;
using TwitterClone.Models;

namespace TwitterClone.Controllers;

[ApiController]
[Route("api/feed")]
public sealed class FeedController(
    IFeedService feedService,
    ICurrentUserAccessor currentUserAccessor) : ControllerBase
{
    [HttpGet("home")]
    [Authorize]
    public async Task<ActionResult<CursorPage<TweetResponse>>> Home([FromQuery] int limit = 20, [FromQuery] string? cursor = null, CancellationToken cancellationToken = default)
    {
        var request = new CursorPaginationRequest { Limit = limit, Cursor = cursor };
        var page = await feedService.GetHomeFeedAsync(currentUserAccessor.GetRequiredUserId(), request, cancellationToken);
        return Ok(page);
    }

    [HttpGet("users/{username}")]
    public async Task<ActionResult<CursorPage<TweetResponse>>> UserTimeline(string username, [FromQuery] int limit = 20, [FromQuery] string? cursor = null, CancellationToken cancellationToken = default)
    {
        var request = new CursorPaginationRequest { Limit = limit, Cursor = cursor };
        var page = await feedService.GetUserTimelineAsync(username, request, cancellationToken);
        return Ok(page);
    }
}
