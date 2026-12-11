using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;

namespace MiniCopilotHub.Controllers;

[ApiController]
[Route("api/v1/registry")]
public sealed class RegistryController(CopilotHubStore store, RegistrySyncService syncService) : ControllerBase
{
    [HttpGet("apps")]
    [AllowAnonymous]
    public async Task<IActionResult> ListApps(CancellationToken ct)
    {
        var apps = await store.ListAppsAsync(ct);
        return Ok(apps);
    }

    [HttpPost("apps")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> UpsertApp([FromBody] UpsertAppRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.AppCode) || string.IsNullOrWhiteSpace(req.BaseUrl))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "AppCode và BaseUrl là bắt buộc." });
        }

        var saved = await store.UpsertAppAsync(req, ct);
        return Ok(saved);
    }

    [HttpPost("sync/{appCode}")]
    [Authorize]
    public async Task<IActionResult> SyncApp(string appCode, CancellationToken ct)
    {
        var authHeader = Request.Headers.Authorization.FirstOrDefault();
        var cookieHeader = Request.Headers.Cookie.FirstOrDefault();
        var result = await syncService.SyncAppApisAsync(appCode, authHeader, cookieHeader, ct);
        return result.SyncStatus == "NotFound" ? NotFound(result) : Ok(result);
    }

    [HttpGet("endpoints")]
    [AllowAnonymous]
    public async Task<IActionResult> ListEndpoints(
        [FromQuery] string? appCode,
        [FromQuery] string? method,
        [FromQuery] string? risk,
        [FromQuery] string? q,
        CancellationToken ct)
    {
        var endpoints = await store.ListEndpointsAsync(appCode, method, risk, q, ct);
        return Ok(endpoints);
    }

    [HttpGet("endpoints/{id}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetEndpoint(string id, CancellationToken ct)
    {
        var ep = await store.GetEndpointByIdAsync(id, ct);
        return ep is null
            ? NotFound(new { error = "ENDPOINT_NOT_FOUND", message = $"Không tìm thấy endpoint '{id}'." })
            : Ok(ep);
    }

    [HttpPost("endpoints")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> UpsertEndpoint([FromBody] UpsertApiEndpointRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.AppCode) || string.IsNullOrWhiteSpace(req.RouteTemplate) || string.IsNullOrWhiteSpace(req.DisplayName))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "AppCode, RouteTemplate và DisplayName là bắt buộc." });
        }

        var saved = await store.UpsertEndpointAsync(req, ct);
        return Created($"/api/v1/registry/endpoints/{saved.Id}", saved);
    }

    [HttpPut("endpoints/{id}")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> UpdateEndpoint(string id, [FromBody] UpsertApiEndpointRequest req, CancellationToken ct)
    {
        var updated = await store.UpdateEndpointAsync(id, req, ct);
        return updated is null
            ? NotFound(new { error = "ENDPOINT_NOT_FOUND", message = $"Không tìm thấy endpoint '{id}'." })
            : Ok(updated);
    }

    [HttpDelete("endpoints/{id}")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> DeleteEndpoint(string id, CancellationToken ct)
    {
        var ok = await store.DeleteEndpointAsync(id, ct);
        return ok
            ? Ok(new { deleted = true, id })
            : NotFound(new { error = "ENDPOINT_NOT_FOUND", message = $"Không tìm thấy endpoint '{id}'." });
    }

    [HttpGet("search")]
    [AllowAnonymous]
    public async Task<IActionResult> SearchCitations([FromQuery] string? q, [FromQuery] string? appCode, CancellationToken ct)
    {
        var hits = await syncService.SearchCitationsAsync(q, appCode, limit: 20, ct);
        return Ok(new
        {
            query = q ?? "",
            appCode = appCode ?? "",
            count = hits.Count,
            items = hits
        });
    }
}
