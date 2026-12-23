using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;

namespace MiniCopilotHub.Controllers;

[ApiController]
[Route("api/v1/rbac")]
public sealed class RbacController(
    CopilotHubStore store,
    ChatbotRbacService rbac,
    HubAuthService auth) : ControllerBase
{
    [HttpGet("policies")]
    [Authorize]
    public async Task<IActionResult> ListPolicies(
        [FromQuery] string? q,
        [FromQuery] string? subjectType,
        [FromQuery] string? appCode,
        CancellationToken ct)
    {
        var policies = await store.ListPoliciesAsync(q, subjectType, appCode, ct);
        return Ok(policies);
    }

    [HttpPost("policies")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> UpsertPolicy([FromBody] UpsertRbacPolicyRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.SubjectType) || string.IsNullOrWhiteSpace(req.SubjectKey))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "SubjectType và SubjectKey là bắt buộc." });
        }

        var session = auth.ResolveSession(HttpContext);
        var saved = await store.UpsertPolicyAsync(req, session.Email, "Tạo/Cập nhật chính sách RBAC từ giao diện quản trị", ct);
        return Created($"/api/v1/rbac/policies/{saved.Id}", saved);
    }

    [HttpPut("policies/{id}")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> UpdatePolicy(string id, [FromBody] UpsertRbacPolicyRequest req, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var updated = await store.UpdatePolicyAsync(id, req, session.Email, "Chỉnh sửa chính sách RBAC", ct);
        return updated is null
            ? NotFound(new { error = "POLICY_NOT_FOUND", message = $"Không tìm thấy chính sách RBAC '{id}'." })
            : Ok(updated);
    }

    [HttpDelete("policies/{id}")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> DeletePolicy(string id, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var ok = await store.DeletePolicyAsync(id, session.Email, ct);
        return ok
            ? Ok(new { deleted = true, id })
            : NotFound(new { error = "POLICY_NOT_FOUND", message = $"Không tìm thấy chính sách RBAC '{id}'." });
    }

    [HttpPost("evaluate")]
    [Authorize]
    public async Task<IActionResult> Evaluate([FromBody] RbacEvaluateRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.RouteTemplate))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "RouteTemplate là bắt buộc." });
        }

        var result = await rbac.EvaluateAccessAsync(req, ct);
        return Ok(result);
    }

    [HttpGet("accounts")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ListAccounts(CancellationToken ct)
    {
        var accounts = await store.ListAccountsAsync(ct);
        return Ok(accounts);
    }

    [HttpPost("accounts/{email}/assign-role")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> AssignAccountRole(string email, [FromBody] AssignAccountRoleRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Roles))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "Roles là bắt buộc." });
        }

        var session = auth.ResolveSession(HttpContext);
        var ip = HubAuthService.ExtractClientIp(HttpContext);
        var (account, policy) = await rbac.AssignAccountRoleAsync(email, req, session.Email, ip, ct);
        return Ok(new { account, policy });
    }

    [HttpGet("history")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> GetHistory([FromQuery] int limit = 100, CancellationToken ct = default)
    {
        var history = await store.ListRbacHistoryAsync(limit, ct);
        return Ok(history);
    }
}
