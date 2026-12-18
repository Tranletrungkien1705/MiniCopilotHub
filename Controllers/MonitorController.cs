using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;

namespace MiniCopilotHub.Controllers;

[ApiController]
[Route("api/v1/monitor")]
public sealed class MonitorController(
    CopilotHubStore store,
    BehaviorMonitorService monitor,
    HubAuthService auth) : ControllerBase
{
    private const string PdfMime = "application/pdf";
    private const string ExcelMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet("events")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ListEvents(
        [FromQuery] string? userEmail,
        [FromQuery] string? appCode,
        [FromQuery] string? outcome,
        [FromQuery] int? minRisk,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var events = await store.ListBehaviorEventsAsync(userEmail, appCode, outcome, minRisk, limit, ct);
        return Ok(events);
    }

    [HttpPost("ingest")]
    [Authorize]
    public async Task<IActionResult> IngestEvent([FromBody] IngestBehaviorEventRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.UserEmail) || string.IsNullOrWhiteSpace(req.PromptText))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "UserEmail và PromptText là bắt buộc." });
        }

        var ip = HubAuthService.ExtractClientIp(HttpContext);
        var (ev, alerts) = await monitor.IngestEventAsync(req, ip, ct);
        return Created($"/api/v1/monitor/events/{ev.Id}", new { @event = ev, triggeredAlerts = alerts });
    }

    [HttpGet("alerts")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ListAlerts([FromQuery] string? status, [FromQuery] int limit = 100, CancellationToken ct = default)
    {
        var alerts = await store.ListAlertsAsync(status, limit, ct);
        return Ok(alerts);
    }

    [HttpPost("alerts/{id}/resolve")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> ResolveAlert(string id, [FromBody] ResolveAlertRequest req, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var resolved = await store.ResolveAlertAsync(id, string.IsNullOrWhiteSpace(req.Status) ? "Resolved" : req.Status, req.Note, session.Email, ct);
        return resolved is null
            ? NotFound(new { error = "ALERT_NOT_FOUND", message = $"Không tìm thấy cảnh báo '{id}'." })
            : Ok(resolved);
    }

    [HttpPost("users/{email}/suspend")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> SuspendUser(string email, [FromBody] SuspendUserRequest? req, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var ip = HubAuthService.ExtractClientIp(HttpContext);
        var account = await monitor.SuspendUserAsync(email, req?.Reason, session.Email, ip, ct);
        return Ok(account);
    }

    [HttpPost("users/{email}/unsuspend")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> UnsuspendUser(string email, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var ip = HubAuthService.ExtractClientIp(HttpContext);
        var account = await monitor.UnsuspendUserAsync(email, session.Email, ip, ct);
        return Ok(account);
    }

    [HttpGet("export/pdf")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ExportPdf(
        [FromQuery] string? userEmail,
        [FromQuery] string? appCode,
        [FromQuery] string? outcome,
        [FromQuery] int? minRisk,
        CancellationToken ct = default)
    {
        var bytes = await monitor.ExportAuditPdfAsync(userEmail, appCode, outcome, minRisk, ct);
        return File(bytes, PdfMime, $"MiniCopilotHub-AuditReport-{DateTime.UtcNow.AddHours(7):yyyyMMdd}.pdf");
    }

    [HttpGet("export/xlsx")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ExportExcel(
        [FromQuery] string? userEmail,
        [FromQuery] string? appCode,
        [FromQuery] string? outcome,
        [FromQuery] int? minRisk,
        CancellationToken ct = default)
    {
        var bytes = await monitor.ExportAuditExcelAsync(userEmail, appCode, outcome, minRisk, ct);
        return File(bytes, ExcelMime, $"MiniCopilotHub-AuditReport-{DateTime.UtcNow.AddHours(7):yyyyMMdd}.xlsx");
    }
}
