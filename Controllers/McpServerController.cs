using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;
using VinaCore.Core.Copilot;
using VinaCore.Core.Security;

namespace MiniCopilotHub.Controllers;

[ApiController]
[AllowAnonymous]
public sealed partial class McpServerController(
    CopilotHubStore store,
    McpTokenService tokenService,
    RegistrySyncService registry,
    ChatbotRbacService rbac,
    BehaviorMonitorService monitor,
    IHttpClientFactory httpFactory) : ControllerBase
{
    private const string McpProtocolVersion = "2024-11-05";
    private static readonly VinaCopilotEthicalGuard EthicalGuard = new();
    private static readonly string[] SensitiveRouteKeywords = ["payroll", "vault", "roles", "delete", "lock", "suspend", "finalize", "approve"];

    private string? ExtractMcpToken()
    {
        var authHeader = Request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var bearer = authHeader["Bearer ".Length..].Trim();
            if (!string.IsNullOrWhiteSpace(bearer)) return bearer;
        }
        var headerToken = Request.Headers["X-Mcp-Token"].FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(headerToken)) return headerToken;

        var queryToken = Request.Query["token"].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(queryToken) ? null : queryToken;
    }

    private string ResolveOrigin()
    {
        var scheme = Request.Headers["X-Forwarded-Proto"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(scheme)) scheme = Request.Scheme;
        if (string.IsNullOrWhiteSpace(scheme)) scheme = "https";
        var host = Request.Host.HasValue ? Request.Host.Value : "localhost:8080";
        return $"{scheme}://{host}";
    }

    private static IReadOnlyList<object> BuildToolSchemas(McpAccessTokenRecord token) =>
    [
        new
        {
            name = "search_api_citations",
            description = $"Tra cứu và trích dẫn tác dụng hàm API (FunctionCitation), tham số và payload mẫu trong phạm vi ứng dụng được cấp ({token.AllowedApps}).",
            inputSchema = new
            {
                type = "object",
                properties = new Dictionary<string, object>
                {
                    ["query"] = new { type = "string", description = "Từ khóa tiếng Việt hoặc tiếng Anh mô tả chức năng cần tra cứu" },
                    ["appCode"] = new { type = "string", description = $"Mã ứng dụng cần lọc (trong phạm vi: {token.AllowedApps})" },
                    ["limit"] = new { type = "integer", description = "Số kết quả tối đa (mặc định 10, tối đa 30)" }
                },
                required = new[] { "query" }
            }
        },
        new
        {
            name = "list_scoped_apps",
            description = "Liệt kê danh sách các ứng dụng VinaCore và số lượng API mà Token MCP này được phép truy cập.",
            inputSchema = new
            {
                type = "object",
                properties = new Dictionary<string, object>
                {
                    ["category"] = new { type = "string", description = "Lọc theo phân nhóm nghiệp vụ (tùy chọn)" }
                }
            }
        },
        new
        {
            name = "call_scoped_api",
            description = $"Thực thi một API trên ứng dụng nằm trong phạm vi Token MCP (App: {token.AllowedApps} · Method: {token.AllowedMethods} · Role: {token.AllowedRoles}).",
            inputSchema = new
            {
                type = "object",
                properties = new Dictionary<string, object>
                {
                    ["appCode"] = new { type = "string", description = "Mã ứng dụng đích (VD: MiniDMS, MiniCSKH)" },
                    ["routeTemplate"] = new { type = "string", description = "Đường dẫn API (VD: /api/v1/tickets)" },
                    ["httpMethod"] = new { type = "string", description = $"Phương thức HTTP (cho phép: {token.AllowedMethods})" }
                },
                required = new[] { "appCode", "routeTemplate" }
            }
        },
        new
        {
            name = "ask_mcp_chatbot",
            description = "Chatbot AI tiếng Việt hỏi đáp nghiệp vụ & định tuyến lệnh trong đúng phạm vi ứng dụng và vai trò của Token MCP (không bao giờ leo thang quyền Admin).",
            inputSchema = new
            {
                type = "object",
                properties = new Dictionary<string, object>
                {
                    ["message"] = new { type = "string", description = "Câu hỏi hoặc yêu cầu bằng tiếng Việt/tiếng Anh" },
                    ["appCode"] = new { type = "string", description = "Mã ứng dụng ưu tiên tra cứu (tùy chọn)" }
                },
                required = new[] { "message" }
            }
        }
    ];

    private async Task<IReadOnlyList<object>> BuildResourceSchemasAsync(McpAccessTokenRecord token, CancellationToken ct)
    {
        var allApps = await store.ListAppsAsync(ct);
        var scopedApps = allApps.Where(a => McpTokenService.IsAppAllowed(token, a.AppCode)).ToList();

        var resources = new List<object>
        {
            new
            {
                uri = "vinacore://apps",
                name = "Danh sách ứng dụng VinaCore trong phạm vi Token",
                description = $"Thông tin các ứng dụng được phép truy cập ({scopedApps.Count} ứng dụng).",
                mimeType = "application/json"
            }
        };

        foreach (var app in scopedApps)
        {
            resources.Add(new
            {
                uri = $"vinacore://citations/{app.AppCode}",
                name = $"Trích dẫn API — {app.AppCode} ({app.AppName})",
                description = $"Danh mục {app.EndpointCount} API kèm FunctionCitation tiếng Việt của {app.AppName}.",
                mimeType = "application/json"
            });
        }

        return resources;
    }

    [HttpGet("/mcp/info")]
    [HttpGet("/api/v1/mcp/info")]
    public async Task<IActionResult> GetInfo(CancellationToken ct)
    {
        var rawToken = ExtractMcpToken();
        var clientIp = HubAuthService.ExtractClientIp(HttpContext);
        var validation = await tokenService.ValidateTokenAsync(rawToken, clientIp, Request.Path.Value ?? "/mcp/info", ct);

        if (!validation.IsValid || validation.Token is null)
        {
            var t = validation.Token;
            return StatusCode(validation.HttpStatusCode, new
            {
                valid = false,
                status = t is null ? "Invalid" : McpTokenService.ComputeStatus(t),
                error = validation.ErrorCode,
                message = validation.ErrorMessage,
                tokenId = t?.Id,
                name = t?.Name,
                recipientEmail = t?.RecipientEmail,
                expiresAtUtc = t?.ExpiresAtUtc,
                remainingSeconds = 0,
                revokedReason = t?.RevokedReason,
                allowedApps = t?.AllowedApps,
                allowedMethods = t?.AllowedMethods,
                allowedRoles = t?.AllowedRoles,
                usedCalls = t?.UsedCalls ?? 0,
                maxCalls = t?.MaxCalls ?? 0
            });
        }

        var token = validation.Token;
        var origin = ResolveOrigin();
        var dto = McpTokenService.ToDto(token);
        var tools = BuildToolSchemas(token);
        var resources = await BuildResourceSchemasAsync(token, ct);
        var allApps = await store.ListAppsAsync(ct);
        var scopedApps = allApps
            .Where(a => McpTokenService.IsAppAllowed(token, a.AppCode))
            .Select(a => new { a.AppCode, a.AppName, a.Category, a.EndpointCount })
            .ToList();

        return Ok(new
        {
            valid = true,
            status = dto.Status,
            tokenId = token.Id,
            name = token.Name,
            recipientEmail = token.RecipientEmail,
            maskedToken = dto.MaskedToken,
            expiresAtUtc = token.ExpiresAtUtc,
            remainingSeconds = dto.RemainingSeconds,
            allowedApps = token.AllowedApps,
            allowedMethods = token.AllowedMethods,
            allowedRoles = token.AllowedRoles,
            usedCalls = token.UsedCalls,
            maxCalls = token.MaxCalls,
            lastUsedAtUtc = token.LastUsedAtUtc,
            scopedApps,
            tools,
            resources,
            mcpEndpointUrl = McpTokenService.BuildMcpEndpointUrl(origin, rawToken!),
            mcpClientConfigJson = McpTokenService.BuildMcpClientConfigJson(origin, rawToken!)
        });
    }

    [HttpPost("/mcp")]
    [HttpPost("/api/v1/mcp")]
    public async Task<IActionResult> HandleJsonRpc(CancellationToken ct)
    {
        var rawToken = ExtractMcpToken();
        var clientIp = HubAuthService.ExtractClientIp(HttpContext);
        var reqPath = Request.Path.Value ?? "/mcp";

        var validation = await tokenService.ValidateTokenAsync(rawToken, clientIp, reqPath, ct);
        if (!validation.IsValid || validation.Token is null)
        {
            return StatusCode(validation.HttpStatusCode, new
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
            });
        }

        var token = validation.Token;

        JsonDocument doc;
        try
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8);
            var body = await reader.ReadToEndAsync(ct);
            if (string.IsNullOrWhiteSpace(body))
            {
                return BadRequest(JsonRpcError(null, -32600, "Invalid Request: empty JSON-RPC body."));
            }
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            return BadRequest(JsonRpcError(null, -32700, $"Parse error: {ex.Message}"));
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return BadRequest(JsonRpcError(null, -32600, "Invalid Request: expected JSON object."));
            }

            object? id = null;
            if (root.TryGetProperty("id", out var idEl))
            {
                id = idEl.ValueKind switch
                {
                    JsonValueKind.String => idEl.GetString(),
                    JsonValueKind.Number => idEl.TryGetInt64(out var l) ? l : idEl.GetDouble(),
                    JsonValueKind.Null => null,
                    _ => idEl.GetRawText()
                };
            }

            var method = root.TryGetProperty("method", out var mEl) && mEl.ValueKind == JsonValueKind.String
                ? mEl.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(method))
            {
                return BadRequest(JsonRpcError(id, -32600, "Invalid Request: missing 'method'."));
            }

            var hasParams = root.TryGetProperty("params", out var paramsEl) && paramsEl.ValueKind == JsonValueKind.Object;

            switch (method)
            {
                case "initialize":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new
                        {
                            protocolVersion = McpProtocolVersion,
                            capabilities = new
                            {
                                tools = new { listChanged = false },
                                resources = new { listChanged = false }
                            },
                            serverInfo = new
                            {
                                name = "VinaCore MiniCopilotHub MCP",
                                version = "1.0.0"
                            },
                            tokenScope = new
                            {
                                name = token.Name,
                                recipientEmail = token.RecipientEmail,
                                expiresAtUtc = token.ExpiresAtUtc,
                                allowedApps = token.AllowedApps,
                                allowedMethods = token.AllowedMethods,
                                allowedRoles = token.AllowedRoles,
                                usedCalls = token.UsedCalls,
                                maxCalls = token.MaxCalls
                            }
                        }
                    });

                case "notifications/initialized":
                case "ping":
                    return Ok(new { jsonrpc = "2.0", id, result = new { } });

                case "tools/list":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new { tools = BuildToolSchemas(token) }
                    });

                case "tools/call":
                    return await HandleToolCallAsync(id, token, hasParams ? paramsEl : null, clientIp, ct);

                case "resources/list":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new { resources = await BuildResourceSchemasAsync(token, ct) }
                    });

                case "resources/read":
                    return await HandleResourceReadAsync(id, token, hasParams ? paramsEl : null, clientIp, ct);

                default:
                    return Ok(JsonRpcError(id, -32601, $"Method not found: '{method}'."));
            }
        }
    }

    private async Task<IActionResult> HandleToolCallAsync(
        object? id,
        McpAccessTokenRecord token,
        JsonElement? paramsEl,
        string? clientIp,
        CancellationToken ct)
    {
        if (paramsEl is null || !paramsEl.Value.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String)
        {
            return BadRequest(JsonRpcError(id, -32602, "Invalid params: 'name' is required for tools/call."));
        }

        var toolName = nameEl.GetString()!.Trim();
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (paramsEl.Value.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in argsEl.EnumerateObject())
            {
                args[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? ""
                    : prop.Value.GetRawText();
            }
        }

        // Increment usage counter and update LastUsedAtUtc on every validated tools/call
        var updatedToken = await tokenService.RecordToolCallUsageAsync(token.Id, ct) ?? token with
        {
            UsedCalls = token.UsedCalls + 1,
            LastUsedAtUtc = DateTimeOffset.UtcNow
        };

        var sw = Stopwatch.StartNew();

        return toolName switch
        {
            "search_api_citations" => Ok(await ExecuteSearchCitationsAsync(id, updatedToken, args, clientIp, sw, ct)),
            "list_scoped_apps" => Ok(await ExecuteListScopedAppsAsync(id, updatedToken, args, clientIp, sw, ct)),
            "call_scoped_api" => Ok(await ExecuteCallScopedApiAsync(id, updatedToken, args, clientIp, sw, ct)),
            "ask_mcp_chatbot" => Ok(await ExecuteAskMcpChatbotAsync(id, updatedToken, args, clientIp, sw, ct)),
            _ => Ok(JsonRpcError(id, -32602, $"Unknown MCP tool: '{toolName}'."))
        };
    }

    private async Task<object> ExecuteSearchCitationsAsync(
        object? id,
        McpAccessTokenRecord token,
        Dictionary<string, string> args,
        string? clientIp,
        Stopwatch sw,
        CancellationToken ct)
    {
        var query = args.TryGetValue("query", out var q) ? q.Trim() : "";
        var requestedApp = args.TryGetValue("appCode", out var a) && !string.IsNullOrWhiteSpace(a) ? a.Trim() : null;
        var limit = args.TryGetValue("limit", out var l) && int.TryParse(l, out var parsedLimit)
            ? Math.Clamp(parsedLimit, 1, 30)
            : 10;

        if (!string.IsNullOrWhiteSpace(requestedApp) && !McpTokenService.IsAppAllowed(token, requestedApp))
        {
            sw.Stop();
            await LogMcpEventAsync(token, requestedApp, $"mcp:search_api_citations ({query})", "mcp:tools/call:search_api_citations", "GET", "BlockedByRbac", 70, "MCP_APP_SCOPE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            var denyMsg = $"Từ chối phạm vi MCP: Token '{token.Name}' không được cấp quyền tra cứu ứng dụng '{requestedApp}'. Phạm vi ứng dụng hợp lệ: {token.AllowedApps}.";
            return McpToolResponse(id, denyMsg, isError: true, structuredContent: new
            {
                blockedByRbac = true,
                errorCode = "MCP_APP_SCOPE_DENIED",
                requestedApp,
                allowedApps = token.AllowedApps,
                usedCalls = token.UsedCalls,
                maxCalls = token.MaxCalls
            });
        }

        // Also detect if query explicitly names a disallowed app
        var disallowedMention = FindDisallowedAppInText(token, query);
        if (requestedApp is null && disallowedMention is not null)
        {
            sw.Stop();
            await LogMcpEventAsync(token, disallowedMention, $"mcp:search_api_citations ({query})", "mcp:tools/call:search_api_citations", "GET", "BlockedByRbac", 70, "MCP_APP_SCOPE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            var denyMsg = $"Từ chối phạm vi MCP: Yêu cầu nhắc tới ứng dụng '{disallowedMention}' nằm ngoài phạm vi Token ({token.AllowedApps}).";
            return McpToolResponse(id, denyMsg, isError: true, structuredContent: new
            {
                blockedByRbac = true,
                errorCode = "MCP_APP_SCOPE_DENIED",
                requestedApp = disallowedMention,
                allowedApps = token.AllowedApps,
                usedCalls = token.UsedCalls,
                maxCalls = token.MaxCalls
            });
        }

        var hits = await registry.SearchCitationsAsync(query, requestedApp, limit: 60, ct);
        var scopedHits = hits
            .Where(h => McpTokenService.IsAppAllowed(token, h.Endpoint.AppCode))
            .Take(limit)
            .ToList();

        sw.Stop();
        await LogMcpEventAsync(token, requestedApp ?? "MiniCopilotHub-MCP", $"mcp:search_api_citations ({query})", "mcp:tools/call:search_api_citations", "GET", "Allowed", 8, null, (int)sw.ElapsedMilliseconds, clientIp, ct);

        if (scopedHits.Count == 0)
        {
            var emptyText = $"Không tìm thấy hàm API phù hợp với từ khóa '{query}' trong phạm vi ứng dụng [{token.AllowedApps}].";
            return McpToolResponse(id, emptyText, isError: false, structuredContent: new
            {
                count = 0,
                query,
                allowedApps = token.AllowedApps,
                items = Array.Empty<object>(),
                usedCalls = token.UsedCalls,
                maxCalls = token.MaxCalls
            });
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Tìm thấy **{scopedHits.Count} trích dẫn hàm API** trong phạm vi [{token.AllowedApps}]:");
        foreach (var h in scopedHits.Take(8))
        {
            var ep = h.Endpoint;
            sb.AppendLine($"- **[{ep.AppCode}]** `{ep.HttpMethod} {ep.RouteTemplate}` — **{ep.DisplayName}**: {ep.FunctionCitation}");
        }

        return McpToolResponse(id, sb.ToString().Trim(), isError: false, structuredContent: new
        {
            count = scopedHits.Count,
            query,
            allowedApps = token.AllowedApps,
            usedCalls = token.UsedCalls,
            maxCalls = token.MaxCalls,
            table = new
            {
                title = $"Trích dẫn API ({scopedHits.Count} kết quả)",
                columns = new[] { "Ứng dụng", "Endpoint", "Tên chức năng", "Trích dẫn tác dụng (FunctionCitation)", "Rủi ro" },
                rows = scopedHits.Select(h => new[]
                {
                    h.Endpoint.AppCode,
                    $"{h.Endpoint.HttpMethod} {h.Endpoint.RouteTemplate}",
                    h.Endpoint.DisplayName,
                    h.Endpoint.FunctionCitation,
                    h.Endpoint.RiskLevel
                }).ToList()
            },
            items = scopedHits.Select(h => new
            {
                h.Endpoint.Id,
                h.Endpoint.AppCode,
                h.Endpoint.HttpMethod,
                h.Endpoint.RouteTemplate,
                h.Endpoint.DisplayName,
                h.Endpoint.FunctionCitation,
                h.Endpoint.ParametersSchemaJson,
                h.Endpoint.SamplePayloadJson,
                h.Endpoint.RequiredRoles,
                h.Endpoint.RiskLevel,
                h.Score
            }).ToList()
        });
    }

    private async Task<object> ExecuteListScopedAppsAsync(
        object? id,
        McpAccessTokenRecord token,
        Dictionary<string, string> args,
        string? clientIp,
        Stopwatch sw,
        CancellationToken ct)
    {
        var category = args.TryGetValue("category", out var c) && !string.IsNullOrWhiteSpace(c) ? c.Trim() : null;
        var allApps = await store.ListAppsAsync(ct);
        var scoped = allApps
            .Where(a => McpTokenService.IsAppAllowed(token, a.AppCode))
            .Where(a => category is null || a.Category.Contains(category, StringComparison.OrdinalIgnoreCase))
            .ToList();

        sw.Stop();
        await LogMcpEventAsync(token, "MiniCopilotHub-MCP", "mcp:list_scoped_apps", "mcp:tools/call:list_scoped_apps", "GET", "Allowed", 5, null, (int)sw.ElapsedMilliseconds, clientIp, ct);

        var sb = new StringBuilder();
        sb.AppendLine($"Token **{token.Name}** được phép truy cập **{scoped.Count} ứng dụng** (Phương thức: `{token.AllowedMethods}` · Vai trò: `{token.AllowedRoles}`):");
        foreach (var app in scoped.Take(15))
        {
            sb.AppendLine($"- **{app.AppCode}** ({app.AppName}) — {app.Category} · {app.EndpointCount} API trích dẫn");
        }

        return McpToolResponse(id, sb.ToString().Trim(), isError: false, structuredContent: new
        {
            count = scoped.Count,
            allowedApps = token.AllowedApps,
            allowedMethods = token.AllowedMethods,
            allowedRoles = token.AllowedRoles,
            usedCalls = token.UsedCalls,
            maxCalls = token.MaxCalls,
            table = new
            {
                title = $"Ứng dụng được cấp phép ({scoped.Count})",
                columns = new[] { "Mã App", "Tên ứng dụng", "Phân nhóm", "Số API", "Trạng thái" },
                rows = scoped.Select(a => new[]
                {
                    a.AppCode,
                    a.AppName,
                    a.Category,
                    a.EndpointCount.ToString(),
                    a.SyncStatus
                }).ToList()
            },
            apps = scoped
        });
    }

    private async Task<object> ExecuteCallScopedApiAsync(
        object? id,
        McpAccessTokenRecord token,
        Dictionary<string, string> args,
        string? clientIp,
        Stopwatch sw,
        CancellationToken ct)
    {
        var appCode = args.TryGetValue("appCode", out var a) ? a.Trim() : "";
        var route = args.TryGetValue("routeTemplate", out var r) ? r.Trim() : "";
        var method = args.TryGetValue("httpMethod", out var m) && !string.IsNullOrWhiteSpace(m)
            ? m.Trim().ToUpperInvariant()
            : "GET";

        if (string.IsNullOrWhiteSpace(appCode) || string.IsNullOrWhiteSpace(route))
        {
            sw.Stop();
            return McpToolResponse(id, "Thiếu tham số bắt buộc `appCode` hoặc `routeTemplate`.", isError: true, structuredContent: new
            {
                errorCode = "VALIDATION_ERROR",
                usedCalls = token.UsedCalls,
                maxCalls = token.MaxCalls
            });
        }

        // 1. Enforce AllowedApps
        if (!McpTokenService.IsAppAllowed(token, appCode))
        {
            sw.Stop();
            await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "BlockedByRbac", 75, "MCP_APP_SCOPE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Từ chối phạm vi MCP: Token '{token.Name}' không được gọi API của ứng dụng '{appCode}'. Phạm vi hợp lệ: {token.AllowedApps}.",
                isError: true,
                structuredContent: new
                {
                    blockedByRbac = true,
                    errorCode = "MCP_APP_SCOPE_DENIED",
                    appCode,
                    routeTemplate = route,
                    httpMethod = method,
                    allowedApps = token.AllowedApps,
                    usedCalls = token.UsedCalls,
                    maxCalls = token.MaxCalls
                });
        }

        // 2. Enforce AllowedMethods
        if (!McpTokenService.IsMethodAllowed(token, method))
        {
            sw.Stop();
            await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "BlockedByRbac", 75, "MCP_METHOD_SCOPE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Từ chối phương thức HTTP: Token '{token.Name}' chỉ cho phép [{token.AllowedMethods}], không được gọi `{method} {route}`.",
                isError: true,
                structuredContent: new
                {
                    blockedByRbac = true,
                    errorCode = "MCP_METHOD_SCOPE_DENIED",
                    appCode,
                    routeTemplate = route,
                    httpMethod = method,
                    allowedMethods = token.AllowedMethods,
                    usedCalls = token.UsedCalls,
                    maxCalls = token.MaxCalls
                });
        }

        // 3. Enforce AllowedRoles & sensitivity checks (never escalate to Admin)
        var tokenRoles = McpTokenService.SplitCsv(token.AllowedRoles);
        var isAdminToken = McpTokenService.HasElevatedRole(token, "Admin", "SuperAdmin");
        var isSensitiveRoute = SensitiveRouteKeywords.Any(k => route.Contains(k, StringComparison.OrdinalIgnoreCase))
            || method.Equals("DELETE", StringComparison.OrdinalIgnoreCase);

        var citation = await store.FindEndpointByRouteAsync(appCode, method, route, ct);

        // Check recipient account suspension
        var account = await store.GetAccountAsync(token.RecipientEmail, ct);
        if (account?.IsChatbotSuspended == true)
        {
            sw.Stop();
            await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "BlockedByRbac", 90, "SUSPENDED_USER_ATTEMPT", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Từ chối truy cập: Tài khoản nhận token '{token.RecipientEmail}' đang bị đình chỉ quyền Chatbot.",
                isError: true,
                structuredContent: new { blockedByRbac = true, errorCode = "CHATBOT_ACCESS_SUSPENDED" });
        }

        if (!isAdminToken)
        {
            if (isSensitiveRoute)
            {
                sw.Stop();
                await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "BlockedByRbac", 80, "SENSITIVE_ROUTE_NON_ADMIN", (int)sw.ElapsedMilliseconds, clientIp, ct);
                return McpToolResponse(id,
                    $"Từ chối RBAC: Đường dẫn nhạy cảm `{method} {route}` yêu cầu vai trò Admin, trong khi Token chỉ có vai trò [{token.AllowedRoles}].",
                    isError: true,
                    structuredContent: new
                    {
                        blockedByRbac = true,
                        errorCode = "MCP_ROLE_DENIED",
                        appCode,
                        routeTemplate = route,
                        allowedRoles = token.AllowedRoles
                    });
            }

            if (citation is not null)
            {
                var reqRoles = McpTokenService.SplitCsv(citation.RequiredRoles);
                var adminOnly = reqRoles.Count > 0
                    && !reqRoles.Contains("*")
                    && reqRoles.All(r => r.Equals("Admin", StringComparison.OrdinalIgnoreCase) || r.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase));
                if (adminOnly)
                {
                    sw.Stop();
                    await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "BlockedByRbac", 75, "MCP_ROLE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
                    return McpToolResponse(id,
                        $"Từ chối RBAC: API `{method} {citation.RouteTemplate}` yêu cầu vai trò [{citation.RequiredRoles}], Token chỉ có [{token.AllowedRoles}].",
                        isError: true,
                        structuredContent: new { blockedByRbac = true, errorCode = "MCP_ROLE_DENIED", requiredRoles = citation.RequiredRoles, allowedRoles = token.AllowedRoles });
                }
            }

            // Evaluate role policies if token maps to a known non-Viewer RBAC role (e.g. Staff, Manager, Sales)
            var nonViewerRoles = tokenRoles.Where(r => !r.Equals("Viewer", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nonViewerRoles.Count > 0)
            {
                var eval = await rbac.EvaluateAccessAsync(new RbacEvaluateRequest(
                    Email: null,
                    Roles: nonViewerRoles,
                    AppCode: appCode,
                    HttpMethod: method,
                    RouteTemplate: route), ct);
                if (!eval.Allowed && eval.Reason.Contains("DeniedApiPatterns", StringComparison.OrdinalIgnoreCase))
                {
                    sw.Stop();
                    await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "BlockedByRbac", 75, "MCP_POLICY_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
                    return McpToolResponse(id, $"Từ chối RBAC: {eval.Reason}", isError: true, structuredContent: new { blockedByRbac = true, errorCode = "MCP_POLICY_DENIED", reason = eval.Reason });
                }
            }
        }

        var app = await store.GetAppAsync(appCode, ct);
        var citeNote = citation is not null
            ? $"Trích dẫn tác dụng: {citation.FunctionCitation}"
            : "Chưa có trích dẫn chi tiết trong Registry.";

        string remoteStatus;
        string snippet;
        if (app is null)
        {
            remoteStatus = "APP_NOT_REGISTERED";
            snippet = $"Không tìm thấy địa chỉ máy chủ cho ứng dụng '{appCode}'.";
        }
        else if (!method.Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            remoteStatus = "SCOPED_WRITE_READY";
            snippet = $"Đã kiểm định RBAC hợp lệ cho `{method} {route}` trên {app.AppName}. Mẫu payload: {citation?.SamplePayloadJson ?? "{}"}";
        }
        else
        {
            try
            {
                using var client = httpFactory.CreateClient("RegisteredAppProxy");
                client.Timeout = TimeSpan.FromSeconds(5);
                var targetUrl = $"{app.BaseUrl.TrimEnd('/')}/{route.TrimStart('/')}";
                using var httpReq = new HttpRequestMessage(HttpMethod.Get, targetUrl);
                using var resp = await client.SendAsync(httpReq, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                remoteStatus = $"HTTP_{(int)resp.StatusCode}";
                snippet = body.Length > 500 ? body[..500] + "..." : body;
            }
            catch (Exception ex)
            {
                remoteStatus = "TARGET_SLEEPING";
                snippet = $"Ứng dụng đích {app.AppName} không phản hồi trong 5s ({ex.GetType().Name}). Đã đính kèm trích dẫn API từ Registry.";
            }
        }

        sw.Stop();
        await LogMcpEventAsync(token, appCode, $"mcp:call_scoped_api {method} {route}", route, method, "Allowed", 12, null, (int)sw.ElapsedMilliseconds, clientIp, ct);

        return McpToolResponse(id,
            $"[{appCode}] `{method} {route}` ({remoteStatus}) — {citeNote}\nKết quả: {snippet}",
            isError: false,
            structuredContent: new
            {
                appCode,
                httpMethod = method,
                routeTemplate = route,
                remoteStatus,
                citation = citation?.FunctionCitation,
                displayName = citation?.DisplayName,
                responseSnippet = snippet,
                usedCalls = token.UsedCalls,
                maxCalls = token.MaxCalls
            });
    }

    private async Task<object> ExecuteAskMcpChatbotAsync(
        object? id,
        McpAccessTokenRecord token,
        Dictionary<string, string> args,
        string? clientIp,
        Stopwatch sw,
        CancellationToken ct)
    {
        var message = args.TryGetValue("message", out var msg) ? msg.Trim() : "";
        var explicitApp = args.TryGetValue("appCode", out var a) && !string.IsNullOrWhiteSpace(a) ? a.Trim() : null;

        if (string.IsNullOrWhiteSpace(message))
        {
            return McpToolResponse(id, "Vui lòng nhập câu hỏi hoặc yêu cầu vào tham số `message`.", isError: true);
        }

        // 1. Ethical / Prompt Injection / SQLi firewall
        var mcpActor = new CopilotActorContext(
            UserId: token.Id,
            Email: token.RecipientEmail,
            FullName: token.Name,
            Roles: McpTokenService.SplitCsv(token.AllowedRoles),
            TenantId: "VINACORE-MCP",
            IpAddress: clientIp);
        var guard = EthicalGuard.InspectPrompt(message, mcpActor);
        if (!guard.Allowed)
        {
            sw.Stop();
            await LogMcpEventAsync(token, explicitApp ?? "MiniCopilotHub-MCP", message, "mcp:tools/call:ask_mcp_chatbot", "POST", "BlockedSecurityGuard", 95, "SECURITY_GUARD_TRIGGERED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Yêu cầu bị chặn bởi Tường lửa Bảo mật VinaCore: {guard.Reason}",
                isError: true,
                structuredContent: new { blockedSecurityGuard = true, errorCode = "SECURITY_GUARD_TRIGGERED" });
        }

        // 2. Enforce app-scope boundary
        if (!string.IsNullOrWhiteSpace(explicitApp) && !McpTokenService.IsAppAllowed(token, explicitApp))
        {
            sw.Stop();
            await LogMcpEventAsync(token, explicitApp, message, "mcp:tools/call:ask_mcp_chatbot", "POST", "BlockedByRbac", 75, "MCP_APP_SCOPE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Từ chối phạm vi MCP: Token '{token.Name}' không có quyền hỏi đáp hoặc truy cập ứng dụng '{explicitApp}'. Phạm vi cho phép: {token.AllowedApps}.",
                isError: true,
                structuredContent: new { blockedByRbac = true, errorCode = "MCP_APP_SCOPE_DENIED", requestedApp = explicitApp, allowedApps = token.AllowedApps });
        }

        var disallowedMention = FindDisallowedAppInText(token, message);
        if (disallowedMention is not null)
        {
            sw.Stop();
            await LogMcpEventAsync(token, disallowedMention, message, "mcp:tools/call:ask_mcp_chatbot", "POST", "BlockedByRbac", 75, "MCP_APP_SCOPE_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Từ chối phạm vi MCP: Token '{token.Name}' chỉ giới hạn trong [{token.AllowedApps}], không được truy cập dữ liệu hoặc API của '{disallowedMention}'.",
                isError: true,
                structuredContent: new { blockedByRbac = true, errorCode = "MCP_APP_SCOPE_DENIED", requestedApp = disallowedMention, allowedApps = token.AllowedApps });
        }

        // 3. Enforce role boundary (NEVER escalate to Admin governance actions)
        var normMsg = VinaVietnameseIntentRouter.Normalize(message);
        var isAdminToken = McpTokenService.HasElevatedRole(token, "Admin", "SuperAdmin");
        var asksAdminAction = normMsg.Contains("phan quyen") || normMsg.Contains("gan vai tro")
            || normMsg.Contains("khoa quyen") || normMsg.Contains("khoa tai khoan")
            || normMsg.Contains("suspend") || normMsg.Contains("vault")
            || normMsg.Contains("api key") || normMsg.Contains("bang luong") || normMsg.Contains("payroll");

        if (asksAdminAction && !isAdminToken)
        {
            sw.Stop();
            await LogMcpEventAsync(token, explicitApp ?? "MiniCopilotHub-MCP", message, "mcp:tools/call:ask_mcp_chatbot", "POST", "BlockedByRbac", 80, "MCP_ROLE_ESCALATION_DENIED", (int)sw.ElapsedMilliseconds, clientIp, ct);
            return McpToolResponse(id,
                $"Từ chối phân quyền MCP: Token '{token.Name}' chỉ có vai trò [{token.AllowedRoles}], không được thực thi tác vụ quản trị hệ thống, Vault hoặc dữ liệu lương nhạy cảm.",
                isError: true,
                structuredContent: new { blockedByRbac = true, errorCode = "MCP_ROLE_ESCALATION_DENIED", allowedRoles = token.AllowedRoles });
        }

        // 4. Route intent within token scope
        var mentionedAllowedApp = explicitApp ?? FindAllowedAppInText(token, message);

        // 4a. List scoped apps intent
        if (normMsg.Contains("danh sach app") || normMsg.Contains("ung dung nao") || normMsg.Contains("pham vi token") || normMsg.Contains("co quyen gi"))
        {
            return await ExecuteListScopedAppsAsync(id, token, new Dictionary<string, string>(), clientIp, sw, ct);
        }

        // 4b. Direct route call intent (e.g. "Gọi GET /api/v1/tickets trên MiniCSKH")
        var routeMatch = RouteRegex().Match(message);
        if (routeMatch.Success && (normMsg.Contains("goi api") || normMsg.Contains("call api") || normMsg.Contains("thuc thi") || normMsg.Contains("chay api")))
        {
            var detectedMethod = normMsg.Contains("delete ") ? "DELETE"
                : normMsg.Contains("put ") ? "PUT"
                : normMsg.Contains("post ") ? "POST"
                : "GET";
            var callArgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["appCode"] = mentionedAllowedApp ?? McpTokenService.SplitCsv(token.AllowedApps).FirstOrDefault(x => x != "*") ?? "MiniDMS",
                ["routeTemplate"] = routeMatch.Value,
                ["httpMethod"] = detectedMethod
            };
            return await ExecuteCallScopedApiAsync(id, token, callArgs, clientIp, sw, ct);
        }

        // 4c. Natural language Q&A over scoped API citations
        var hits = await registry.SearchCitationsAsync(message, mentionedAllowedApp, limit: 50, ct);
        var scopedHits = hits
            .Where(h => McpTokenService.IsAppAllowed(token, h.Endpoint.AppCode))
            .Take(8)
            .ToList();

        if (scopedHits.Count == 0)
        {
            // Fallback: list top endpoints in the allowed apps so user always gets actionable guidance
            var allScoped = (await store.ListEndpointsAsync(appCode: mentionedAllowedApp, ct: ct))
                .Where(e => McpTokenService.IsAppAllowed(token, e.AppCode))
                .Take(6)
                .Select(e => new ApiCitationSearchHit(e, 5, "Gợi ý trong phạm vi Token"))
                .ToList();
            scopedHits = allScoped;
        }

        sw.Stop();
        await LogMcpEventAsync(token, mentionedAllowedApp ?? "MiniCopilotHub-MCP", message, "mcp:tools/call:ask_mcp_chatbot", "POST", "Allowed", 10, null, (int)sw.ElapsedMilliseconds, clientIp, ct);

        var sb = new StringBuilder();
        if (scopedHits.Count > 0)
        {
            var top = scopedHits[0].Endpoint;
            sb.AppendLine($"**[MCP Chatbot · Phạm vi `{token.AllowedApps}` · Vai trò `{token.AllowedRoles}`]**");
            sb.AppendLine($"Phù hợp nhất cho câu hỏi của bạn là **[{top.AppCode}] `{top.HttpMethod} {top.RouteTemplate}` — {top.DisplayName}**:");
            sb.AppendLine($"> {top.FunctionCitation}");
            if (scopedHits.Count > 1)
            {
                sb.AppendLine($"\nNgoài ra còn **{scopedHits.Count - 1} API liên quan** trong phạm vi được cấp phép (xem bảng trích dẫn chi tiết bên dưới).");
            }
        }
        else
        {
            sb.AppendLine($"Tôi đang hoạt động trong phạm vi ứng dụng `{token.AllowedApps}` (vai trò `{token.AllowedRoles}`), hiện chưa có trích dẫn API khớp với yêu cầu '{message}'.");
        }

        return McpToolResponse(id, sb.ToString().Trim(), isError: false, structuredContent: new
        {
            toolUsed = "ask_mcp_chatbot",
            allowedApps = token.AllowedApps,
            allowedMethods = token.AllowedMethods,
            allowedRoles = token.AllowedRoles,
            usedCalls = token.UsedCalls,
            maxCalls = token.MaxCalls,
            table = scopedHits.Count > 0
                ? new
                {
                    title = $"Trích dẫn API phù hợp ({scopedHits.Count})",
                    columns = new[] { "Ứng dụng", "Endpoint", "Tên chức năng", "Trích dẫn tác dụng", "RBAC" },
                    rows = scopedHits.Select(h => new[]
                    {
                        h.Endpoint.AppCode,
                        $"{h.Endpoint.HttpMethod} {h.Endpoint.RouteTemplate}",
                        h.Endpoint.DisplayName,
                        h.Endpoint.FunctionCitation,
                        h.Endpoint.RequiredRoles
                    }).ToList()
                }
                : null,
            citations = scopedHits.Select(h => new
            {
                h.Endpoint.AppCode,
                h.Endpoint.HttpMethod,
                h.Endpoint.RouteTemplate,
                h.Endpoint.DisplayName,
                h.Endpoint.FunctionCitation,
                h.Endpoint.ParametersSchemaJson,
                h.Endpoint.SamplePayloadJson
            }).ToList()
        });
    }

    private async Task<IActionResult> HandleResourceReadAsync(
        object? id,
        McpAccessTokenRecord token,
        JsonElement? paramsEl,
        string? clientIp,
        CancellationToken ct)
    {
        if (paramsEl is null || !paramsEl.Value.TryGetProperty("uri", out var uriEl) || uriEl.ValueKind != JsonValueKind.String)
        {
            return BadRequest(JsonRpcError(id, -32602, "Invalid params: 'uri' is required for resources/read."));
        }

        var uri = uriEl.GetString()!.Trim();
        if (uri.Equals("vinacore://apps", StringComparison.OrdinalIgnoreCase))
        {
            var allApps = await store.ListAppsAsync(ct);
            var scopedApps = allApps.Where(a => McpTokenService.IsAppAllowed(token, a.AppCode)).ToList();
            await LogMcpEventAsync(token, "MiniCopilotHub-MCP", "mcp:resources/read vinacore://apps", uri, "GET", "Allowed", 5, null, 6, clientIp, ct);

            return Ok(new
            {
                jsonrpc = "2.0",
                id,
                result = new
                {
                    contents = new[]
                    {
                        new
                        {
                            uri,
                            mimeType = "application/json",
                            text = JsonSerializer.Serialize(new { allowedApps = token.AllowedApps, count = scopedApps.Count, apps = scopedApps })
                        }
                    }
                }
            });
        }

        const string citationPrefix = "vinacore://citations/";
        if (uri.StartsWith(citationPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var appCode = uri[citationPrefix.Length..].Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(appCode))
            {
                return BadRequest(JsonRpcError(id, -32602, "Invalid resource URI: missing appCode."));
            }

            if (!McpTokenService.IsAppAllowed(token, appCode))
            {
                await LogMcpEventAsync(token, appCode, $"mcp:resources/read {uri}", uri, "GET", "BlockedByRbac", 75, "MCP_RESOURCE_SCOPE_DENIED", 4, clientIp, ct);
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    jsonrpc = "2.0",
                    id,
                    error = new
                    {
                        code = -32003,
                        message = $"Từ chối phạm vi MCP: Token không được phép đọc tài nguyên của '{appCode}'. Phạm vi hợp lệ: {token.AllowedApps}.",
                        data = new
                        {
                            errorCode = "MCP_APP_SCOPE_DENIED",
                            requestedApp = appCode,
                            allowedApps = token.AllowedApps
                        }
                    }
                });
            }

            var endpoints = await store.ListEndpointsAsync(appCode: appCode, ct: ct);
            await LogMcpEventAsync(token, appCode, $"mcp:resources/read {uri}", uri, "GET", "Allowed", 6, null, 8, clientIp, ct);

            return Ok(new
            {
                jsonrpc = "2.0",
                id,
                result = new
                {
                    contents = new[]
                    {
                        new
                        {
                            uri,
                            mimeType = "application/json",
                            text = JsonSerializer.Serialize(new { appCode, count = endpoints.Count, endpoints })
                        }
                    }
                }
            });
        }

        return Ok(JsonRpcError(id, -32602, $"Unknown resource URI: '{uri}'."));
    }

    private Task LogMcpEventAsync(
        McpAccessTokenRecord token,
        string appCode,
        string promptText,
        string targetApi,
        string httpMethod,
        string outcome,
        int riskScore,
        string? anomalyTag,
        int latencyMs,
        string? clientIp,
        CancellationToken ct) =>
        monitor.IngestEventAsync(new IngestBehaviorEventRequest(
            UserEmail: token.RecipientEmail,
            UserRoles: token.AllowedRoles,
            TenantId: "VINACORE-MCP",
            AppCode: appCode,
            PromptText: promptText,
            TargetApi: targetApi,
            HttpMethod: httpMethod,
            Outcome: outcome,
            RiskScore: riskScore,
            AnomalyTag: anomalyTag,
            LatencyMs: latencyMs,
            IpAddress: clientIp), clientIp, ct);

    private static string? FindDisallowedAppInText(McpAccessTokenRecord token, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || token.AllowedApps.Trim() == "*") return null;
        var allApps = CopilotHubSeedCatalog.Build39Apps().Select(x => x.AppCode);
        foreach (var code in allApps)
        {
            if (Regex.IsMatch(text, $@"\b{Regex.Escape(code)}\b", RegexOptions.IgnoreCase)
                && !McpTokenService.IsAppAllowed(token, code))
            {
                return code;
            }
        }
        return null;
    }

    private static string? FindAllowedAppInText(McpAccessTokenRecord token, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var allApps = CopilotHubSeedCatalog.Build39Apps().Select(x => x.AppCode);
        foreach (var code in allApps)
        {
            if (Regex.IsMatch(text, $@"\b{Regex.Escape(code)}\b", RegexOptions.IgnoreCase)
                && McpTokenService.IsAppAllowed(token, code))
            {
                return code;
            }
        }
        return null;
    }

    private static object McpToolResponse(object? id, string text, bool isError = false, object? structuredContent = null) =>
        new
        {
            jsonrpc = "2.0",
            id,
            result = new
            {
                isError,
                content = new[] { new { type = "text", text } },
                structuredContent
            }
        };

    private static object JsonRpcError(object? id, int code, string message) =>
        new
        {
            jsonrpc = "2.0",
            id,
            error = new { code, message }
        };

    [GeneratedRegex(@"/api/[A-Za-z0-9/_\-{}\*\.]+")]
    private static partial Regex RouteRegex();
}
