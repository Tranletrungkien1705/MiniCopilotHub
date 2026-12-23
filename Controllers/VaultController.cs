using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;

namespace MiniCopilotHub.Controllers;

[ApiController]
[Route("api/v1/vault")]
public sealed class VaultController(
    CopilotHubStore store,
    VaultCryptoService crypto,
    HubAuthService auth) : ControllerBase
{
    [HttpGet("keys")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager,Auditor")]
    public async Task<IActionResult> ListKeys(CancellationToken ct)
    {
        var keys = await store.ListVaultKeysAsync(ct);
        return Ok(keys);
    }

    [HttpPost("keys")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> CreateKey([FromBody] CreateVaultKeyRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new { error = "VALIDATION_ERROR", message = "Tên khóa Vault là bắt buộc." });
        }

        var session = auth.ResolveSession(HttpContext);
        var created = await store.CreateVaultKeyAsync(req, session.Email, ct);
        return Created($"/api/v1/vault/keys/{created.Id}", created);
    }

    [HttpPut("keys/{id}")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> UpdateKey(string id, [FromBody] UpdateVaultKeyRequest req, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var updated = await store.UpdateVaultKeyAsync(id, req, session.Email, ct);
        return updated is null
            ? NotFound(new { error = "KEY_NOT_FOUND", message = $"Không tìm thấy khóa Vault '{id}'." })
            : Ok(updated);
    }

    [HttpPost("keys/{id}/toggle")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> ToggleKey(string id, CancellationToken ct)
    {
        var session = auth.ResolveSession(HttpContext);
        var toggled = await store.ToggleVaultKeyAsync(id, session.Email, ct);
        return toggled is null
            ? NotFound(new { error = "KEY_NOT_FOUND", message = $"Không tìm thấy khóa Vault '{id}'." })
            : Ok(toggled);
    }

    [HttpPost("keys/{id}/test")]
    [Authorize(Roles = "Admin,SuperAdmin,Manager")]
    public async Task<IActionResult> TestKey(string id, CancellationToken ct)
    {
        var rec = await store.GetVaultKeyRecordAsync(id, ct);
        if (rec is null)
        {
            return NotFound(new { error = "KEY_NOT_FOUND", message = $"Không tìm thấy khóa Vault '{id}'." });
        }

        var now = DateTimeOffset.UtcNow;
        var success = false;
        string status;
        string detail;

        if (string.IsNullOrWhiteSpace(rec.EncryptedSecret))
        {
            status = "MISSING_SECRET";
            detail = "Chưa cấu hình khóa thật trong Vault.";
        }
        else
        {
            try
            {
                var plain = crypto.Decrypt(rec.EncryptedSecret);
                if (plain.StartsWith("ENV_BOUND:", StringComparison.OrdinalIgnoreCase))
                {
                    var envName = plain["ENV_BOUND:".Length..];
                    var envVal = Environment.GetEnvironmentVariable(envName);
                    if (!string.IsNullOrWhiteSpace(envVal))
                    {
                        success = true;
                        status = "OK_ENV_VERIFIED";
                        detail = $"Biến môi trường {envName} đã nạp hợp lệ & sẵn sàng định tuyến.";
                    }
                    else
                    {
                        status = "ENV_NOT_CONFIGURED";
                        detail = $"Chưa cấu hình khóa thật (biến môi trường {envName} hiện đang trống).";
                    }
                }
                else
                {
                    var validEndpoint = string.IsNullOrWhiteSpace(rec.EndpointUrl) || Uri.TryCreate(rec.EndpointUrl, UriKind.Absolute, out _);
                    success = plain.Length >= 8 && validEndpoint;
                    status = success ? "OK_DECRYPTED_VALID" : "INVALID_FORMAT";
                    detail = success
                        ? $"Giải mã AES-256-GCM thành công, định dạng khóa {rec.Provider} hợp lệ (đã ẩn giá trị gốc)."
                        : "Độ dài khóa quá ngắn (<8 ký tự) hoặc Endpoint URL không hợp lệ.";
                }
            }
            catch
            {
                status = "DECRYPT_FAILED";
                detail = "Không thể giải mã khóa với COPILOT_VAULT_MASTER_KEY hiện tại.";
            }
        }

        await store.RecordVaultKeyTestAsync(id, status, now, ct);
        return Ok(new VaultTestResult(id, success, status, detail, now));
    }

    [HttpDelete("keys/{id}")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> DeleteKey(string id, CancellationToken ct)
    {
        var deleted = await store.DeleteVaultKeyAsync(id, ct);
        return deleted
            ? Ok(new { deleted = true, id })
            : NotFound(new { error = "KEY_NOT_FOUND", message = $"Không tìm thấy khóa Vault '{id}'." });
    }
}
