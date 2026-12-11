using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;

namespace MiniCopilotHub.Controllers;

[ApiController]
public sealed class DashboardController(CopilotHubStore store) : ControllerBase
{
    [HttpGet("/api/v1/dashboard/summary")]
    [AllowAnonymous]
    public async Task<IActionResult> GetSummary(CancellationToken ct)
    {
        var summary = await store.GetDashboardSummaryAsync(ct);
        return Ok(summary);
    }

    [HttpGet("/api/v1/notifications/feed")]
    [AllowAnonymous]
    public async Task<IActionResult> GetNotificationsFeed(CancellationToken ct)
    {
        var feed = await store.GetNotificationFeedAsync(ct);
        return Ok(feed);
    }
}
