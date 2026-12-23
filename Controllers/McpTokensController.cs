using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;

namespace MiniCopilotHub.Controllers;

[ApiController]
[Route("api/v1/mcp-tokens")]
public sealed class McpTokensController(
    McpTokenService tokenService,
    HubAuthService auth) : ControllerBase
{
    private string ResolveOrigin()
    {
        var scheme = Request.Headers["X-Forwarded-Proto"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(scheme)) scheme = Request.Scheme;
        if (string.IsNullOrWhiteSpace(scheme)) scheme = "https";
        var host = Request.Host.HasValue ? Request.Host.Value : "localhost:8080";
        return $"{scheme}://{host}";
    }

    [HttpGet]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ListTokens(CancellationToken ct)
    {
        var tokens = await tokenService.ListTokensAsync(ct);
        return Ok(tokens);
    }

    [HttpPost]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> CreateToken([FromBody] CreateMcpTokenRequest req, CancellationToken ct)
    {
        try
        {
            var session = auth.ResolveSession(HttpContext);
            var created = await tokenService.CreateTokenAsync(req, session.Email, ResolveOrigin(), ct);
            return Created($"/api/v1/mcp-tokens/{created.Token.Id}", created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = ex.Message });
        }
    }

    [HttpGet("{id}/share-bundle")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> GetShareBundle(string id, CancellationToken ct)
    {
        var (bundle, errorCode, errorMessage) = await tokenService.GetShareBundleAsync(id, ResolveOrigin(), ct);
        if (bundle is null)
        {
            if (errorCode == "MCP_TOKEN_NOT_FOUND")
            {
                return NotFound(new { error = errorCode, message = errorMessage });
            }
            return BadRequest(new { error = errorCode, message = errorMessage });
        }
        return Ok(bundle);
    }

    [HttpPost("{id}/extend")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> ExtendToken(string id, [FromBody] ExtendMcpTokenRequest req, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var (token, errorCode, errorMessage) = await tokenService.ExtendTokenAsync(id, req, session.Email, ct);
        if (token is null)
        {
            return errorCode == "MCP_TOKEN_NOT_FOUND"
                ? NotFound(new { error = errorCode, message = errorMessage })
                : BadRequest(new { error = errorCode, message = errorMessage });
        }
        return Ok(token);
    }

    [HttpPost("{id}/revoke")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> RevokeToken(string id, [FromBody] RevokeMcpTokenRequest? req, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var (token, errorCode, errorMessage) = await tokenService.RevokeTokenAsync(id, req, session.Email, ct);
        if (token is null)
        {
            return NotFound(new { error = errorCode, message = errorMessage });
        }
        return Ok(token);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> DeleteToken(string id, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var deleted = await tokenService.DeleteTokenAsync(id, session.Email, ct);
        return deleted
            ? Ok(new { deleted = true, id })
            : NotFound(new { error = "MCP_TOKEN_NOT_FOUND", message = $"Không tìm thấy Token MCP '{id}'." });
    }
}
