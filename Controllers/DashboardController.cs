using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;

namespace MiniCopilotHub.Controllers;

[ApiController]
public sealed class DashboardController(CopilotHubStore store) : ControllerBase
{
    // Cảnh báo và lịch sử phân quyền có email, câu hỏi của từng người: chỉ người quản trị xem.
    private bool CanSeePeople => new[] { "Admin", "SuperAdmin", "Manager", "Auditor" }.Any(User.IsInRole);

    [HttpGet("/api/v1/dashboard/summary")]
    [Authorize]
    public async Task<IActionResult> GetSummary(CancellationToken ct)
    {
        var summary = await store.GetDashboardSummaryAsync(ct);
        return Ok(CanSeePeople ? summary : summary with { RecentAlerts = [], OpenAlerts = 0, SuspendedUsers = 0, HighRiskEvents24h = 0, RiskDistribution = [], CanSeePeople = false });
    }

    [HttpGet("/api/v1/notifications/feed")]
    [Authorize]
    public async Task<IActionResult> GetNotificationsFeed(CancellationToken ct)
    {
        var feed = await store.GetNotificationFeedAsync(ct);
        return Ok(CanSeePeople ? feed : new NotificationFeedResponse([]));
    }
}
