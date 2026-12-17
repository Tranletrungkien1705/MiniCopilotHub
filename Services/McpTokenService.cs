using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc.Filters;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;

namespace MiniCopilotHub.Services;

public sealed class McpTokenService(
    CopilotHubStore store,
    VaultCryptoService crypto,
    BehaviorMonitorService monitor)
{
    public const string TokenHeaderPrefix = "vc_mcp_";

    private static readonly string[] ValidHttpMethods = ["GET", "POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] ValidRoles = ["Viewer", "Guest", "User", "Staff", "Sales", "Dealer", "Auditor", "Manager", "Admin", "SuperAdmin"];

    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true
    };

    public static string GenerateRawToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var b64url = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return TokenHeaderPrefix + b64url;
    }

    public static string ExtractPrefix(string rawToken)
    {
        var trimmed = rawToken.Trim();
        return trimmed.Length <= 14 ? trimmed : trimmed[..14];
    }

    public static string ComputeSha256Hex(string rawToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ComputeStatus(McpAccessTokenRecord rec, DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        if (rec.IsRevoked) return "Revoked";
        if (now >= rec.ExpiresAtUtc) return "Expired";
        if (rec.MaxCalls > 0 && rec.UsedCalls >= rec.MaxCalls) return "QuotaExceeded";
        return "Active";
    }

    public static long ComputeRemainingSeconds(McpAccessTokenRecord rec, DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        if (rec.IsRevoked || now >= rec.ExpiresAtUtc) return 0;
        return Math.Max(0L, (long)Math.Floor((rec.ExpiresAtUtc - now).TotalSeconds));
    }

    public static McpAccessTokenDto ToDto(McpAccessTokenRecord rec, DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        var status = ComputeStatus(rec, now);
        var remaining = ComputeRemainingSeconds(rec, now);
        var masked = string.IsNullOrWhiteSpace(rec.TokenPrefix)
            ? "vc_mcp_****"
            : $"{rec.TokenPrefix}...";

        return new McpAccessTokenDto(
            Id: rec.Id,
            Name: rec.Name,
            RecipientEmail: rec.RecipientEmail,
            TokenPrefix: rec.TokenPrefix,
            MaskedToken: masked,
            AllowedApps: rec.AllowedApps,
            AllowedMethods: rec.AllowedMethods,
            AllowedRoles: rec.AllowedRoles,
            MaxCalls: rec.MaxCalls,
            UsedCalls: rec.UsedCalls,
            ExpiresAtUtc: rec.ExpiresAtUtc,
            RemainingSeconds: remaining,
            Status: status,
            IsRevoked: rec.IsRevoked,
            RevokedReason: rec.RevokedReason,
            LastUsedAtUtc: rec.LastUsedAtUtc,
            CreatedBy: rec.CreatedBy,
            CreatedAtUtc: rec.CreatedAtUtc);
    }

    public static string BuildWebChatLink(string origin, string rawToken)
    {
        var cleanOrigin = origin.TrimEnd('/');
        return $"{cleanOrigin}/mcp-chat?token={Uri.EscapeDataString(rawToken)}";
    }

    public static string BuildMcpEndpointUrl(string origin, string rawToken)
    {
        var cleanOrigin = origin.TrimEnd('/');
        return $"{cleanOrigin}/mcp?token={Uri.EscapeDataString(rawToken)}";
    }

    public static string BuildMcpClientConfigJson(string origin, string rawToken)
    {
        var cleanOrigin = origin.TrimEnd('/');
        var configObj = new
        {
            mcpServers = new Dictionary<string, object>
            {
                ["vinacore-copilothub"] = new
                {
                    url = $"{cleanOrigin}/mcp",
                    transport = "streamable-http",
                    headers = new Dictionary<string, string>
                    {
                        ["Authorization"] = $"Bearer {rawToken}"
                    }
                }
            }
        };
        return JsonSerializer.Serialize(configObj, PrettyJson);
    }

    public static string NormalizeApps(string? allowedApps)
    {
        if (string.IsNullOrWhiteSpace(allowedApps)) return "*";
        var parts = allowedApps
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (parts.Count == 0 || parts.Contains("*")) return "*";
        return string.Join(",", parts);
    }

    public static string NormalizeMethods(string? allowedMethods)
    {
        if (string.IsNullOrWhiteSpace(allowedMethods)) return "GET";
        var parts = allowedMethods
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.ToUpperInvariant())
            .Where(m => m == "*" || ValidHttpMethods.Contains(m, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (parts.Count == 0) return "GET";
        if (parts.Contains("*")) return "GET,POST,PUT,PATCH,DELETE";
        return string.Join(",", parts);
    }

    public static string NormalizeRoles(string? allowedRoles)
    {
        if (string.IsNullOrWhiteSpace(allowedRoles)) return "Viewer";
        var parts = allowedRoles
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(r => ValidRoles.FirstOrDefault(v => v.Equals(r, StringComparison.OrdinalIgnoreCase)))
            .Where(r => r is not null)
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return parts.Count == 0 ? "Viewer" : string.Join(",", parts);
    }

    public static IReadOnlyList<string> SplitCsv(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public static bool IsAppAllowed(McpAccessTokenRecord token, string? appCode)
    {
        if (string.IsNullOrWhiteSpace(appCode)) return true;
        var apps = SplitCsv(token.AllowedApps);
        if (apps.Count == 0 || apps.Contains("*")) return true;
        return apps.Any(a => a.Equals(appCode.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsMethodAllowed(McpAccessTokenRecord token, string? httpMethod)
    {
        if (string.IsNullOrWhiteSpace(httpMethod)) return false;
        var methods = SplitCsv(token.AllowedMethods);
        if (methods.Contains("*")) return true;
        return methods.Any(m => m.Equals(httpMethod.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static bool HasElevatedRole(McpAccessTokenRecord token, params string[] requiredRoles)
    {
        var tokenRoles = SplitCsv(token.AllowedRoles);
        return requiredRoles.Any(req => tokenRoles.Any(r => r.Equals(req, StringComparison.OrdinalIgnoreCase)));
    }

    public async Task<IReadOnlyList<McpAccessTokenDto>> ListTokensAsync(CancellationToken ct = default)
    {
        var records = await store.ListMcpTokensAsync(ct);
        var now = DateTimeOffset.UtcNow;
        return records.Select(r => ToDto(r, now)).ToList();
    }

    public async Task<CreateMcpTokenResponse> CreateTokenAsync(
        CreateMcpTokenRequest req,
        string actorEmail,
        string origin,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            throw new ArgumentException("Tên Token MCP là bắt buộc.");
        }

        var now = DateTimeOffset.UtcNow;
        DateTimeOffset expiresAtUtc;

        if (req.ExpiresAtUtc.HasValue)
        {
            expiresAtUtc = req.ExpiresAtUtc.Value.ToUniversalTime();
        }
        else if (req.ExpiresInMinutes.HasValue && req.ExpiresInMinutes.Value > 0)
        {
            expiresAtUtc = now.AddMinutes(req.ExpiresInMinutes.Value);
        }
        else
        {
            throw new ArgumentException("Vui lòng cấu hình thời gian hết hạn hợp lệ (expiresInMinutes hoặc expiresAtUtc ở tương lai).");
        }

        if (expiresAtUtc <= now)
        {
            throw new ArgumentException("Thời gian hết hạn (expiresAtUtc) phải lớn hơn thời điểm hiện tại.");
        }

        var rawToken = GenerateRawToken();
        var prefix = ExtractPrefix(rawToken);
        var hash = ComputeSha256Hex(rawToken);
        var encrypted = crypto.Encrypt(rawToken);

        var rec = new McpAccessTokenRecord(
            Id: $"mcp-{Guid.NewGuid().ToString("N")[..10]}",
            Name: req.Name.Trim(),
            RecipientEmail: string.IsNullOrWhiteSpace(req.RecipientEmail)
                ? "guest-share@vinacore.vn"
                : req.RecipientEmail.Trim().ToLowerInvariant(),
            TokenPrefix: prefix,
            TokenHashSha256: hash,
            EncryptedToken: encrypted,
            AllowedApps: NormalizeApps(req.AllowedApps),
            AllowedMethods: NormalizeMethods(req.AllowedMethods),
            AllowedRoles: NormalizeRoles(req.AllowedRoles),
            MaxCalls: Math.Max(0, req.MaxCalls ?? 0),
            UsedCalls: 0,
            ExpiresAtUtc: expiresAtUtc,
            IsRevoked: false,
            RevokedReason: null,
            LastUsedAtUtc: null,
            CreatedBy: string.IsNullOrWhiteSpace(actorEmail) ? "admin@vinacore.vn" : actorEmail.Trim().ToLowerInvariant(),
            CreatedAtUtc: now);

        await store.InsertMcpTokenAsync(rec, ct);

        await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
            Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
            ActorEmail: rec.CreatedBy,
            TargetSubject: $"McpToken:{rec.Id} ({rec.RecipientEmail})",
            ActionType: "CREATE_MCP_TOKEN",
            BeforeJson: "{}",
            AfterJson: JsonSerializer.Serialize(new
            {
                rec.Id,
                rec.Name,
                rec.RecipientEmail,
                rec.TokenPrefix,
                rec.AllowedApps,
                rec.AllowedMethods,
                rec.AllowedRoles,
                rec.MaxCalls,
                rec.ExpiresAtUtc
            }),
            Reason: $"Tạo Token MCP chia sẻ có hạn dùng đến {rec.ExpiresAtUtc:yyyy-MM-dd HH:mm} UTC",
            CreatedAtUtc: now), ct);

        return new CreateMcpTokenResponse(
            Token: ToDto(rec, now),
            RawToken: rawToken,
            WebChatLink: BuildWebChatLink(origin, rawToken),
            McpEndpointUrl: BuildMcpEndpointUrl(origin, rawToken),
            McpClientConfigJson: BuildMcpClientConfigJson(origin, rawToken));
    }

    public async Task<(McpShareBundleDto? Bundle, string? ErrorCode, string? ErrorMessage)> GetShareBundleAsync(
        string id,
        string origin,
        CancellationToken ct = default)
    {
        var rec = await store.GetMcpTokenByIdAsync(id, ct);
        if (rec is null)
        {
            return (null, "MCP_TOKEN_NOT_FOUND", $"Không tìm thấy Token MCP '{id}'.");
        }

        var now = DateTimeOffset.UtcNow;
        var status = ComputeStatus(rec, now);
        if (rec.IsRevoked)
        {
            return (null, "MCP_TOKEN_REVOKED", "Token MCP này đã bị thu hồi — không thể giải mã hoặc chia sẻ lại liên kết.");
        }
        if (now >= rec.ExpiresAtUtc)
        {
            return (null, "MCP_TOKEN_EXPIRED", "Token MCP này đã hết hạn — hãy gia hạn trước khi lấy lại liên kết chia sẻ.");
        }
        if (rec.MaxCalls > 0 && rec.UsedCalls >= rec.MaxCalls)
        {
            return (null, "MCP_TOKEN_QUOTA_EXCEEDED", "Token MCP đã sử dụng hết hạn mức lượt gọi cho phép.");
        }

        var rawToken = crypto.Decrypt(rec.EncryptedToken);
        var dto = ToDto(rec, now);
        var bundle = new McpShareBundleDto(
            TokenId: rec.Id,
            Name: rec.Name,
            RecipientEmail: rec.RecipientEmail,
            RawToken: rawToken,
            MaskedToken: dto.MaskedToken,
            Status: status,
            ExpiresAtUtc: rec.ExpiresAtUtc,
            RemainingSeconds: dto.RemainingSeconds,
            AllowedApps: rec.AllowedApps,
            AllowedMethods: rec.AllowedMethods,
            AllowedRoles: rec.AllowedRoles,
            MaxCalls: rec.MaxCalls,
            UsedCalls: rec.UsedCalls,
            WebChatLink: BuildWebChatLink(origin, rawToken),
            McpEndpointUrl: BuildMcpEndpointUrl(origin, rawToken),
            McpClientConfigJson: BuildMcpClientConfigJson(origin, rawToken));

        return (bundle, null, null);
    }

    public async Task<(McpAccessTokenDto? Token, string? ErrorCode, string? ErrorMessage)> ExtendTokenAsync(
        string id,
        ExtendMcpTokenRequest req,
        string actorEmail,
        CancellationToken ct = default)
    {
        var rec = await store.GetMcpTokenByIdAsync(id, ct);
        if (rec is null)
        {
            return (null, "MCP_TOKEN_NOT_FOUND", $"Không tìm thấy Token MCP '{id}'.");
        }
        if (rec.IsRevoked)
        {
            return (null, "MCP_TOKEN_REVOKED", "Không thể gia hạn Token MCP đã bị thu hồi vĩnh viễn.");
        }

        var now = DateTimeOffset.UtcNow;
        DateTimeOffset newExpiry;
        if (req.NewExpiresAtUtc.HasValue)
        {
            newExpiry = req.NewExpiresAtUtc.Value.ToUniversalTime();
        }
        else if (req.ExtendMinutes.HasValue && req.ExtendMinutes.Value > 0)
        {
            // If already expired, extend from current time so the token is revived cleanly; otherwise add onto existing expiry.
            var baseTime = rec.ExpiresAtUtc > now ? rec.ExpiresAtUtc : now;
            newExpiry = baseTime.AddMinutes(req.ExtendMinutes.Value);
        }
        else
        {
            return (null, "VALIDATION_ERROR", "Vui lòng cung cấp extendMinutes (> 0) hoặc newExpiresAtUtc ở tương lai.");
        }

        if (newExpiry <= now)
        {
            return (null, "VALIDATION_ERROR", "Thời gian hết hạn mới phải nằm trong tương lai.");
        }

        var updated = await store.UpdateMcpTokenExpiryAsync(id, newExpiry, ct);
        if (updated is null)
        {
            return (null, "MCP_TOKEN_NOT_FOUND", $"Không tìm thấy Token MCP '{id}'.");
        }

        var actor = string.IsNullOrWhiteSpace(actorEmail) ? "admin@vinacore.vn" : actorEmail.Trim().ToLowerInvariant();
        var reason = string.IsNullOrWhiteSpace(req.Reason)
            ? $"Gia hạn Token MCP '{rec.Name}' đến {newExpiry:yyyy-MM-dd HH:mm} UTC"
            : req.Reason.Trim();

        await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
            Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
            ActorEmail: actor,
            TargetSubject: $"McpToken:{rec.Id} ({rec.RecipientEmail})",
            ActionType: "EXTEND_MCP_TOKEN",
            BeforeJson: JsonSerializer.Serialize(new { rec.Id, rec.ExpiresAtUtc }),
            AfterJson: JsonSerializer.Serialize(new { updated.Id, updated.ExpiresAtUtc }),
            Reason: reason,
            CreatedAtUtc: now), ct);

        return (ToDto(updated, now), null, null);
    }

    public async Task<(McpAccessTokenDto? Token, string? ErrorCode, string? ErrorMessage)> RevokeTokenAsync(
        string id,
        RevokeMcpTokenRequest? req,
        string actorEmail,
        CancellationToken ct = default)
    {
        var rec = await store.GetMcpTokenByIdAsync(id, ct);
        if (rec is null)
        {
            return (null, "MCP_TOKEN_NOT_FOUND", $"Không tìm thấy Token MCP '{id}'.");
        }

        var now = DateTimeOffset.UtcNow;
        var reason = string.IsNullOrWhiteSpace(req?.Reason)
            ? "Thu hồi Token MCP theo yêu cầu Quản trị viên"
            : req.Reason.Trim();

        var revoked = await store.RevokeMcpTokenAsync(id, reason, ct);
        if (revoked is null)
        {
            return (null, "MCP_TOKEN_NOT_FOUND", $"Không tìm thấy Token MCP '{id}'.");
        }

        var actor = string.IsNullOrWhiteSpace(actorEmail) ? "admin@vinacore.vn" : actorEmail.Trim().ToLowerInvariant();
        await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
            Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
            ActorEmail: actor,
            TargetSubject: $"McpToken:{rec.Id} ({rec.RecipientEmail})",
            ActionType: "REVOKE_MCP_TOKEN",
            BeforeJson: JsonSerializer.Serialize(new { rec.Id, rec.IsRevoked, rec.ExpiresAtUtc }),
            AfterJson: JsonSerializer.Serialize(new { revoked.Id, revoked.IsRevoked, revoked.RevokedReason }),
            Reason: reason,
            CreatedAtUtc: now), ct);

        return (ToDto(revoked, now), null, null);
    }

    public async Task<bool> DeleteTokenAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        var existing = await store.GetMcpTokenByIdAsync(id, ct);
        if (existing is null) return false;

        var deleted = await store.DeleteMcpTokenAsync(id, ct);
        if (deleted)
        {
            var actor = string.IsNullOrWhiteSpace(actorEmail) ? "admin@vinacore.vn" : actorEmail.Trim().ToLowerInvariant();
            await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
                Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
                ActorEmail: actor,
                TargetSubject: $"McpToken:{existing.Id} ({existing.RecipientEmail})",
                ActionType: "DELETE_MCP_TOKEN",
                BeforeJson: JsonSerializer.Serialize(new { existing.Id, existing.Name, existing.RecipientEmail }),
                AfterJson: "{}",
                Reason: $"Xóa Token MCP '{existing.Name}'",
                CreatedAtUtc: DateTimeOffset.UtcNow), ct);
        }
        return deleted;
    }

    public async Task<McpTokenValidationResult> ValidateTokenAsync(
        string? rawToken,
        string? clientIp,
        string requestPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            await LogDeniedAttemptAsync("anonymous-mcp@external", "Guest", requestPath, "Thiếu Token MCP (Authorization: Bearer hoặc ?token=)", "MCP_TOKEN_INVALID", 70, clientIp, ct);
            return new McpTokenValidationResult(
                IsValid: false,
                HttpStatusCode: StatusCodes.Status401Unauthorized,
                ErrorCode: "MCP_TOKEN_INVALID",
                ErrorMessage: "Thiếu Token MCP xác thực. Vui lòng cung cấp Authorization: Bearer vc_mcp_... hoặc tham số ?token=...",
                Token: null);
        }

        var hash = ComputeSha256Hex(rawToken);
        var rec = await store.GetMcpTokenByHashAsync(hash, ct);
        if (rec is null)
        {
            await LogDeniedAttemptAsync("unknown-mcp@external", "Guest", requestPath, "Token MCP không tồn tại hoặc sai chữ ký", "MCP_TOKEN_INVALID", 75, clientIp, ct);
            return new McpTokenValidationResult(
                IsValid: false,
                HttpStatusCode: StatusCodes.Status401Unauthorized,
                ErrorCode: "MCP_TOKEN_INVALID",
                ErrorMessage: "Token MCP không hợp lệ hoặc đã bị xóa.",
                Token: null);
        }

        if (rec.IsRevoked)
        {
            await LogDeniedAttemptAsync(rec.RecipientEmail, rec.AllowedRoles, requestPath, $"Sử dụng Token MCP đã thu hồi '{rec.Name}' ({rec.Id})", "MCP_TOKEN_REVOKED", 80, clientIp, ct);
            return new McpTokenValidationResult(
                IsValid: false,
                HttpStatusCode: StatusCodes.Status401Unauthorized,
                ErrorCode: "MCP_TOKEN_REVOKED",
                ErrorMessage: $"Token MCP đã bị thu hồi: {rec.RevokedReason ?? "Vui lòng liên hệ Quản trị viên để cấp lại."}",
                Token: rec);
        }

        var now = DateTimeOffset.UtcNow;
        if (now >= rec.ExpiresAtUtc)
        {
            await LogDeniedAttemptAsync(rec.RecipientEmail, rec.AllowedRoles, requestPath, $"Sử dụng Token MCP đã hết hạn '{rec.Name}' ({rec.Id})", "MCP_TOKEN_EXPIRED", 65, clientIp, ct);
            return new McpTokenValidationResult(
                IsValid: false,
                HttpStatusCode: StatusCodes.Status401Unauthorized,
                ErrorCode: "MCP_TOKEN_EXPIRED",
                ErrorMessage: $"Token MCP đã hết hạn lúc {rec.ExpiresAtUtc:yyyy-MM-dd HH:mm} UTC — vui lòng liên hệ Quản trị viên để gia hạn hoặc cấp mới.",
                Token: rec);
        }

        if (rec.MaxCalls > 0 && rec.UsedCalls >= rec.MaxCalls)
        {
            await LogDeniedAttemptAsync(rec.RecipientEmail, rec.AllowedRoles, requestPath, $"Token MCP '{rec.Name}' đã vượt hạn mức {rec.UsedCalls}/{rec.MaxCalls}", "MCP_TOKEN_QUOTA_EXCEEDED", 60, clientIp, ct);
            return new McpTokenValidationResult(
                IsValid: false,
                HttpStatusCode: StatusCodes.Status429TooManyRequests,
                ErrorCode: "MCP_TOKEN_QUOTA_EXCEEDED",
                ErrorMessage: $"Token MCP đã đạt giới hạn lượt gọi tối đa ({rec.UsedCalls}/{rec.MaxCalls}).",
                Token: rec);
        }

        return new McpTokenValidationResult(
            IsValid: true,
            HttpStatusCode: StatusCodes.Status200OK,
            ErrorCode: null,
            ErrorMessage: null,
            Token: rec);
    }

    public Task<McpAccessTokenRecord?> RecordToolCallUsageAsync(string tokenId, CancellationToken ct = default) =>
        store.IncrementMcpTokenUsageAsync(tokenId, DateTimeOffset.UtcNow, ct);

    public static string? ExtractMcpToken(HttpRequest request)
    {
        var authHeader = request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var bearer = authHeader["Bearer ".Length..].Trim();
            if (!string.IsNullOrWhiteSpace(bearer)) return bearer;
        }
        var headerToken = request.Headers["X-Mcp-Token"].FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(headerToken)) return headerToken;

        var queryToken = request.Query["token"].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(queryToken) ? null : queryToken;
    }

    private Task LogDeniedAttemptAsync(
        string userEmail,
        string roles,
        string targetApi,
        string promptText,
        string anomalyTag,
        int riskScore,
        string? clientIp,
        CancellationToken ct) =>
        monitor.IngestEventAsync(new IngestBehaviorEventRequest(
            UserEmail: userEmail,
            UserRoles: roles,
            TenantId: "VINACORE-MCP",
            AppCode: "MiniCopilotHub-MCP",
            PromptText: $"[MCP-DENIED:{anomalyTag}] {promptText}",
            TargetApi: targetApi,
            HttpMethod: "POST",
            Outcome: "BlockedByRbac",
            RiskScore: riskScore,
            AnomalyTag: anomalyTag,
            LatencyMs: 3,
            IpAddress: clientIp), clientIp, ct);
}

public static class McpTokenAuthConstants
{
    public const string ValidationItemKey = "McpTokenValidationResult";
}

public sealed class McpTokenRequirement : IAuthorizationRequirement;

public sealed class McpTokenAuthorizationHandler(McpTokenService tokenService)
    : AuthorizationHandler<McpTokenRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        McpTokenRequirement requirement)
    {
        var http = context.Resource as HttpContext
            ?? (context.Resource as AuthorizationFilterContext)?.HttpContext;
        if (http is null)
        {
            context.Fail(new AuthorizationFailureReason(this, "MCP_HTTP_CONTEXT_MISSING"));
            return;
        }

        var rawToken = McpTokenService.ExtractMcpToken(http.Request);
        var clientIp = HubAuthService.ExtractClientIp(http);
        var reqPath = http.Request.Path.Value ?? "/mcp";

        var validation = await tokenService.ValidateTokenAsync(rawToken, clientIp, reqPath, http.RequestAborted);
        http.Items[McpTokenAuthConstants.ValidationItemKey] = validation;

        if (validation.IsValid && validation.Token is not null)
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(this, validation.ErrorCode ?? "MCP_TOKEN_INVALID"));
        }
    }
}

public sealed class McpAuthorizationMiddlewareResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (!authorizeResult.Succeeded &&
            context.Items.TryGetValue(McpTokenAuthConstants.ValidationItemKey, out var obj) &&
            obj is McpTokenValidationResult validation)
        {
            context.Response.StatusCode = validation.HttpStatusCode;
            await context.Response.WriteAsJsonAsync(new
            {
                jsonrpc = "2.0",
                id = (object?)null,
                error = new
                {
                    code = validation.HttpStatusCode == StatusCodes.Status429TooManyRequests ? -32029 : -32001,
                    message = validation.ErrorMessage,
                    data = new
                    {
                        errorCode = validation.ErrorCode,
                        status = validation.Token is null ? "Invalid" : McpTokenService.ComputeStatus(validation.Token)
                    }
                },
                errorCode = validation.ErrorCode
            }, context.RequestAborted);
            return;
        }

        await _defaultHandler.HandleAsync(next, context, policy, authorizeResult);
    }
}
