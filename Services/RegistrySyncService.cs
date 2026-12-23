using System.Text.Json;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using VinaCore.Core.Copilot;

namespace MiniCopilotHub.Services;

public sealed class RegistrySyncService(CopilotHubStore store, IHttpClientFactory httpFactory)
{
    private static readonly HashSet<string> TrustedHosts = CopilotHubSeedCatalog.Build39Apps().Select(a => new Uri(a.BaseUrl).Host).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Phiên đăng nhập của người dùng chỉ được gửi tới app trong danh mục gốc qua HTTPS, không gửi tới địa chỉ người khác nhập vào.</summary>
    public static bool IsTrustedHost(string? baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && TrustedHosts.Contains(uri.Host);

    public async Task<SyncAppResult> SyncAppApisAsync(
        string appCode,
        string? authorizationHeader = null,
        string? cookieHeader = null,
        CancellationToken ct = default)
    {
        var app = await store.GetAppAsync(appCode, ct);
        if (app is null)
        {
            return new SyncAppResult(appCode, "", "NotFound", 0, 0, 0, $"Không tìm thấy ứng dụng '{appCode}' trong danh mục.", DateTimeOffset.UtcNow);
        }

        var now = DateTimeOffset.UtcNow;
        var targetUrl = $"{app.BaseUrl.TrimEnd('/')}/api/v1/copilot/apis";
        var added = 0;
        var updated = 0;
        var discovered = 0;

        try
        {
            using var client = httpFactory.CreateClient("RegistrySync");
            client.Timeout = TimeSpan.FromSeconds(6);
            using var req = new HttpRequestMessage(HttpMethod.Get, targetUrl);
            var trusted = IsTrustedHost(app.BaseUrl);
            if (trusted && !string.IsNullOrWhiteSpace(authorizationHeader))
            {
                req.Headers.TryAddWithoutValidation("Authorization", authorizationHeader);
            }
            if (trusted && !string.IsNullOrWhiteSpace(cookieHeader))
            {
                req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            }

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var statusMsg = $"HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}) — giữ nguyên danh mục đã trích dẫn.";
                await store.UpdateAppSyncStatusAsync(app.AppCode, $"Sleeping/HTTP{(int)resp.StatusCode}", now, ct);
                return new SyncAppResult(app.AppCode, app.BaseUrl, $"Sleeping/HTTP{(int)resp.StatusCode}", 0, 0, 0, statusMsg, now);
            }

            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("apis", out var apisEl) || apisEl.ValueKind != JsonValueKind.Array)
            {
                await store.UpdateAppSyncStatusAsync(app.AppCode, "SyncedEmpty", now, ct);
                return new SyncAppResult(app.AppCode, app.BaseUrl, "SyncedEmpty", 0, 0, 0, "Ứng dụng phản hồi hợp lệ nhưng không có danh sách API mới.", now);
            }

            foreach (var item in apisEl.EnumerateArray())
            {
                var method = item.TryGetProperty("httpMethod", out var hm) ? hm.GetString()?.Trim().ToUpperInvariant() : "GET";
                var route = item.TryGetProperty("routeTemplate", out var rt) ? rt.GetString()?.Trim() : null;
                if (string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(route)) continue;
                discovered++;

                var summary = item.TryGetProperty("summary", out var sm) ? sm.GetString()?.Trim() : null;
                var groupName = item.TryGetProperty("groupName", out var gn) ? gn.GetString()?.Trim() : app.AppCode;
                var roles = item.TryGetProperty("allowedRoles", out var rl) && rl.ValueKind == JsonValueKind.Array
                    ? string.Join(",", rl.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)))
                    : string.Empty;
                var paramsJson = item.TryGetProperty("parameters", out var prm) ? prm.GetRawText() : "{}";

                var existing = await store.FindEndpointByRouteAsync(app.AppCode, method, route, ct);
                if (existing is null)
                {
                    var isWrite = method is "POST" or "PUT" or "PATCH" or "DELETE";
                    await store.UpsertEndpointAsync(new UpsertApiEndpointRequest(
                        AppCode: app.AppCode,
                        HttpMethod: method,
                        RouteTemplate: route,
                        ControllerAction: $"{groupName}.{method}",
                        DisplayName: !string.IsNullOrWhiteSpace(summary) ? summary : $"{method} {route}",
                        FunctionCitation: !string.IsNullOrWhiteSpace(summary)
                            ? $"[Auto-Synced từ {app.AppName}] {summary}. Đường dẫn: {method} {route}."
                            : $"[Auto-Synced từ {app.AppName}] API {method} {route} thuộc phân hệ {groupName}.",
                        SourceReference: $"{app.AppCode}:/api/v1/copilot/apis",
                        ParametersSchemaJson: paramsJson,
                        SamplePayloadJson: "{}",
                        RequiredRoles: string.IsNullOrWhiteSpace(roles) ? (isWrite ? "Manager,Admin,SuperAdmin" : "Staff,Manager,Admin,SuperAdmin") : roles,
                        RiskLevel: isWrite ? "Medium" : "Low",
                        RequiresConfirmation: isWrite,
                        Enabled: true), ct);
                    added++;
                }
                else
                {
                    // Preserve custom FunctionCitation — only refresh schema/roles metadata
                    await store.UpdateEndpointAsync(existing.Id, new UpsertApiEndpointRequest(
                        AppCode: existing.AppCode,
                        HttpMethod: existing.HttpMethod,
                        RouteTemplate: existing.RouteTemplate,
                        ControllerAction: existing.ControllerAction,
                        DisplayName: existing.DisplayName,
                        FunctionCitation: existing.FunctionCitation,
                        SourceReference: existing.SourceReference,
                        ParametersSchemaJson: paramsJson == "{}" ? existing.ParametersSchemaJson : paramsJson,
                        SamplePayloadJson: existing.SamplePayloadJson,
                        RequiredRoles: string.IsNullOrWhiteSpace(existing.RequiredRoles) ? roles : existing.RequiredRoles,
                        RiskLevel: existing.RiskLevel,
                        RequiresConfirmation: existing.RequiresConfirmation,
                        Enabled: existing.Enabled), ct);
                    updated++;
                }
            }

            await store.UpdateAppSyncStatusAsync(app.AppCode, "Synced", now, ct);
            return new SyncAppResult(
                app.AppCode, app.BaseUrl, "Synced", discovered, added, updated,
                $"Đồng bộ thành công từ {app.AppName}: phát hiện {discovered} API (thêm mới {added}, cập nhật metadata {updated}, bảo toàn FunctionCitation tùy chỉnh).",
                now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            await store.UpdateAppSyncStatusAsync(app.AppCode, "Sleeping", now, ct);
            return new SyncAppResult(
                app.AppCode, app.BaseUrl, "Sleeping", 0, 0, 0,
                $"Container {app.AppName} đang ngủ hoặc hết thời gian chờ 6s ({ex.GetType().Name}). Giữ nguyên dữ liệu trích dẫn hiện có trong Registry.",
                now);
        }
    }

    public async Task<IReadOnlyList<ApiCitationSearchHit>> SearchCitationsAsync(
        string? query,
        string? appCode = null,
        int limit = 15,
        CancellationToken ct = default)
    {
        var all = await store.ListEndpointsAsync(appCode: appCode, ct: ct);
        if (string.IsNullOrWhiteSpace(query))
        {
            return all.Take(limit)
                .Select(ep => new ApiCitationSearchHit(ep, 10, "Danh mục mặc định"))
                .ToList();
        }

        var normQuery = VinaVietnameseIntentRouter.Normalize(query);
        var tokens = normQuery
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 2)
            .Distinct()
            .ToArray();

        var scored = new List<ApiCitationSearchHit>();
        foreach (var ep in all)
        {
            var normApp = VinaVietnameseIntentRouter.Normalize(ep.AppCode);
            var normName = VinaVietnameseIntentRouter.Normalize(ep.DisplayName);
            var normCite = VinaVietnameseIntentRouter.Normalize(ep.FunctionCitation);
            var normRoute = VinaVietnameseIntentRouter.Normalize(ep.RouteTemplate);
            var normAction = VinaVietnameseIntentRouter.Normalize(ep.ControllerAction);

            var score = 0;
            var reasons = new List<string>();

            if (normName.Contains(normQuery, StringComparison.Ordinal))
            {
                score += 24;
                reasons.Add("Khớp chính xác tên hàm");
            }
            if (normCite.Contains(normQuery, StringComparison.Ordinal))
            {
                score += 18;
                reasons.Add("Khớp trích dẫn tác dụng");
            }
            if (normRoute.Contains(normQuery, StringComparison.Ordinal))
            {
                score += 20;
                reasons.Add("Khớp đường dẫn API");
            }
            if (normApp.Equals(normQuery, StringComparison.Ordinal))
            {
                score += 22;
                reasons.Add("Khớp mã ứng dụng");
            }

            foreach (var tok in tokens)
            {
                if (normApp.Contains(tok, StringComparison.Ordinal))
                {
                    score += 10;
                    if (!reasons.Contains("Ứng dụng")) reasons.Add("Ứng dụng");
                }
                if (normName.Contains(tok, StringComparison.Ordinal))
                {
                    score += 8;
                    if (!reasons.Contains("Tên chức năng")) reasons.Add("Tên chức năng");
                }
                if (normCite.Contains(tok, StringComparison.Ordinal))
                {
                    score += 5;
                    if (!reasons.Contains("Trích dẫn nghiệp vụ")) reasons.Add("Trích dẫn nghiệp vụ");
                }
                if (normRoute.Contains(tok, StringComparison.Ordinal) || normAction.Contains(tok, StringComparison.Ordinal))
                {
                    score += 6;
                    if (!reasons.Contains("Route/Controller")) reasons.Add("Route/Controller");
                }
            }

            if (score > 0)
            {
                scored.Add(new ApiCitationSearchHit(ep, score, string.Join(" · ", reasons)));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Endpoint.AppCode, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit, 1, 50))
            .ToList();
    }
}
