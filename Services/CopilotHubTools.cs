using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using VinaCore.Core.Copilot;

namespace MiniCopilotHub.Services;

internal static partial class CopilotPromptParser
{
    public static string? ExtractEmail(IReadOnlyDictionary<string, object?> args)
    {
        foreach (var key in new[] { "email", "userEmail", "targetEmail", "account" })
        {
            if (args.TryGetValue(key, out var val) && val is not null)
            {
                var m = EmailRegex().Match(val.ToString() ?? "");
                if (m.Success) return m.Value.ToLowerInvariant();
            }
        }
        var q = args.TryGetValue("query", out var qv) ? qv?.ToString() ?? "" : "";
        var qm = EmailRegex().Match(q);
        return qm.Success ? qm.Value.ToLowerInvariant() : null;
    }

    public static string? ExtractRole(IReadOnlyDictionary<string, object?> args)
    {
        if (args.TryGetValue("roles", out var r) && !string.IsNullOrWhiteSpace(r?.ToString())) return r.ToString()!.Trim();
        if (args.TryGetValue("role", out var r2) && !string.IsNullOrWhiteSpace(r2?.ToString())) return r2.ToString()!.Trim();

        var q = args.TryGetValue("query", out var qv) ? qv?.ToString() ?? "" : "";
        // Remove email addresses before matching role keywords so "staff@vinacore.vn" does not match role "Staff"
        var qWithoutEmails = EmailRegex().Replace(q, " ");
        var known = new[] { "SuperAdmin", "Admin", "Manager", "Auditor", "Sales", "Dealer", "Staff", "User", "Guest" };
        var found = known.Where(k => Regex.IsMatch(qWithoutEmails, $@"\b{Regex.Escape(k)}\b", RegexOptions.IgnoreCase)).ToList();
        return found.Count > 0 ? string.Join(",", found) : null;
    }

    public static string? ExtractAppCode(IReadOnlyDictionary<string, object?> args)
    {
        if (args.TryGetValue("appCode", out var a) && !string.IsNullOrWhiteSpace(a?.ToString())) return a.ToString()!.Trim();
        if (args.TryGetValue("appScope", out var s) && !string.IsNullOrWhiteSpace(s?.ToString())) return s.ToString()!.Trim();

        var q = args.TryGetValue("query", out var qv) ? qv?.ToString() ?? "" : "";
        var apps = CopilotHubSeedCatalog.Build39Apps().Select(x => x.AppCode).Append("MiniCopilotHub");
        var matched = apps.Where(code => q.Contains(code, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return matched.Count > 0 ? string.Join(",", matched) : null;
    }

    public static string? ExtractRoute(IReadOnlyDictionary<string, object?> args)
    {
        foreach (var key in new[] { "routeTemplate", "route", "apiPattern", "path" })
        {
            if (args.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v?.ToString())) return v.ToString()!.Trim();
        }
        var q = args.TryGetValue("query", out var qv) ? qv?.ToString() ?? "" : "";
        var m = RouteRegex().Match(q);
        return m.Success ? m.Value : null;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"/api/[A-Za-z0-9/_\-{}\*\.]+")]
    private static partial Regex RouteRegex();
}

public sealed class LookupApiCitationsTool(RegistrySyncService registry) : IVinaCopilotTool
{
    public string Name => "lookup_api_citations";
    public string DisplayName => "Tra cứu & Trích dẫn Tác dụng Hàm API (39 App)";
    public string Description => "Tra cứu và trích dẫn chi tiết tác dụng, tham số, vai trò yêu cầu và mức rủi ro của các hàm API trên 39 ứng dụng VinaCore.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles => ["*"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("query", "string", "Từ khóa tiếng Việt hoặc tiếng Anh mô tả chức năng cần tra cứu", true),
        new("appCode", "string", "Mã ứng dụng cần lọc (VD: MiniDMS, MiniHR, MiniAccounting)", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "trích dẫn", "tra cứu api", "tác dụng hàm", "tìm api", "hàm api",
        "function citation", "endpoint", "danh sách api", "api nào"
    ];

    public async Task<CopilotToolResult> ExecuteAsync(IReadOnlyDictionary<string, object?> arguments, CopilotActorContext actor, CancellationToken ct = default)
    {
        var query = arguments.TryGetValue("query", out var qv) ? qv?.ToString() : null;
        var appCode = CopilotPromptParser.ExtractAppCode(arguments);
        // If multi-app extracted, only filter when single app explicitly named
        var singleApp = appCode is not null && !appCode.Contains(',') ? appCode : null;

        var hits = await registry.SearchCitationsAsync(query, singleApp, limit: 10, ct);
        if (hits.Count == 0 && singleApp is not null)
        {
            hits = await registry.SearchCitationsAsync(null, singleApp, limit: 10, ct);
        }

        if (hits.Count == 0)
        {
            return new CopilotToolResult(
                Summary: $"Không tìm thấy hàm API phù hợp với từ khóa '{query}' trong danh mục 39 ứng dụng.",
                EntityCode: "API_NOT_FOUND");
        }

        var top = hits[0].Endpoint;
        var rows = hits.Select(h => (IReadOnlyList<string>)
        [
            h.Endpoint.AppCode,
            $"{h.Endpoint.HttpMethod} {h.Endpoint.RouteTemplate}",
            h.Endpoint.DisplayName,
            h.Endpoint.FunctionCitation,
            $"{h.Endpoint.RequiredRoles} | {h.Endpoint.RiskLevel}"
        ]).ToList();

        return new CopilotToolResult(
            Summary: $"Tìm thấy {hits.Count} hàm API khớp nhất. Nổi bật: [{top.AppCode}] `{top.HttpMethod} {top.RouteTemplate}` — **{top.DisplayName}**: {top.FunctionCitation}",
            Table: new CopilotTableData(
                Title: $"Trích dẫn Hàm API ({hits.Count} kết quả)",
                Columns: ["Ứng dụng", "Endpoint", "Tên chức năng", "Trích dẫn tác dụng (FunctionCitation)", "RBAC & Rủi ro"],
                Rows: rows),
            EntityCode: top.Id,
            RawData: hits);
    }
}

public sealed class QueryUserBehaviorTool(CopilotHubStore store) : IVinaCopilotTool
{
    public string Name => "query_user_behavior";
    public string DisplayName => "Giám sát Hành vi Người dùng & Cảnh báo Bất thường";
    public string Description => "Truy vấn sự kiện hành vi người dùng, cảnh báo bất thường đang mở, và danh sách tài khoản rủi ro cao / bị chặn 403.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles => ["Admin", "SuperAdmin", "Manager"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("userEmail", "string", "Email người dùng cần kiểm tra (tùy chọn)", false),
        new("appCode", "string", "Mã ứng dụng cần lọc (tùy chọn)", false),
        new("query", "string", "Câu hỏi tiếng Việt về hành vi hoặc cảnh báo", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "hành vi", "giám sát", "cảnh báo bất thường", "bị chặn 403", "rủi ro cao",
        "dò quét", "alert", "behavior", "bất thường", "audit"
    ];

    public async Task<CopilotToolResult> ExecuteAsync(IReadOnlyDictionary<string, object?> arguments, CopilotActorContext actor, CancellationToken ct = default)
    {
        var email = CopilotPromptParser.ExtractEmail(arguments);
        var appCode = CopilotPromptParser.ExtractAppCode(arguments);
        var singleApp = appCode is not null && !appCode.Contains(',') ? appCode : null;

        var alerts = await store.ListAlertsAsync(limit: 20, ct: ct);
        var openAlerts = alerts.Where(a => a.Status is "Open" or "Investigating").ToList();
        var events = await store.ListBehaviorEventsAsync(userEmail: email, appCode: singleApp, limit: 15, ct: ct);
        var accounts = await store.ListAccountsAsync(ct);
        var highRiskAccounts = accounts.Where(a => a.RiskScore >= 65 || a.IsChatbotSuspended).ToList();

        var rows = openAlerts.Take(10).Select(a => (IReadOnlyList<string>)
        [
            a.Severity,
            a.RuleCode,
            a.UserEmail,
            a.AppCode,
            a.Title,
            a.Status
        ]).ToList();

        var summary = $"Tổng quan Giám sát Hành vi: hiện có **{openAlerts.Count} cảnh báo mở/đang điều tra**, **{highRiskAccounts.Count} tài khoản rủi ro cao hoặc đang khóa**, và **{events.Count} sự kiện gần nhất**" +
            (email is not null ? $" cho tài khoản `{email}`." : ".");

        return new CopilotToolResult(
            Summary: summary,
            Table: new CopilotTableData(
                Title: "Cảnh báo Hành vi & An ninh Copilot",
                Columns: ["Mức độ", "Quy tắc", "Tài khoản", "Ứng dụng", "Tiêu đề cảnh báo", "Trạng thái"],
                Rows: rows),
            ExportLinks:
            [
                new("Xuất báo cáo PDF A4", "PDF", "/api/v1/monitor/export/pdf"),
                new("Xuất báo cáo Excel (.xlsx)", "XLSX", "/api/v1/monitor/export/xlsx")
            ],
            EntityCode: "BEHAVIOR_SUMMARY",
            RawData: new { openAlerts, highRiskAccounts, recentEvents = events });
    }
}

public sealed class AssignUserRoleViaCopilotTool(ChatbotRbacService rbac) : IVinaCopilotTool
{
    public string Name => "assign_user_role_via_copilot";
    public string DisplayName => "Phân quyền Tài khoản & Phạm vi App qua Copilot";
    public string Description => "Cập nhật vai trò (Admin/Manager/Staff/Sales) và phạm vi ứng dụng Chatbot cho tài khoản người dùng (bắt buộc xác nhận 2 bước và ghi audit bất biến).";
    public CopilotAccessMode AccessMode => CopilotAccessMode.Mutating;
    public IReadOnlyList<string> AllowedRoles => ["Admin", "SuperAdmin"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("email", "string", "Email tài khoản cần phân quyền", true),
        new("roles", "string", "Vai trò cần gán (VD: Manager, Staff, Sales, Admin)", true),
        new("appScope", "string", "Danh sách ứng dụng được phép (VD: MiniDMS,MiniSales hoặc *)", false),
        new("reason", "string", "Lý do thay đổi phân quyền", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "phân quyền", "gán vai trò", "cấp vai trò", "gán quyền", "assign role", "nâng quyền", "đổi vai trò"
    ];

    public async Task<CopilotToolResult> ExecuteAsync(IReadOnlyDictionary<string, object?> arguments, CopilotActorContext actor, CancellationToken ct = default)
    {
        var email = CopilotPromptParser.ExtractEmail(arguments);
        if (string.IsNullOrWhiteSpace(email))
        {
            return new CopilotToolResult("Thiếu email tài khoản cần phân quyền (VD: 'Phân quyền Manager trên MiniDMS cho staff@vinacore.vn').", EntityCode: "VALIDATION_ERROR");
        }

        var roles = CopilotPromptParser.ExtractRole(arguments) ?? "Manager";
        var appScope = CopilotPromptParser.ExtractAppCode(arguments) ?? "MiniDMS";
        var reason = arguments.TryGetValue("reason", out var rv) && !string.IsNullOrWhiteSpace(rv?.ToString())
            ? rv.ToString()!.Trim()
            : $"Phân quyền qua Copilot Governance bởi {actor.Email ?? actor.UserId}";

        var (account, policy) = await rbac.AssignAccountRoleAsync(
            email,
            new AssignAccountRoleRequest(roles, appScope, reason),
            actor.Email ?? actor.UserId,
            actor.IpAddress,
            ct);

        return new CopilotToolResult(
            Summary: $"Đã cập nhật phân quyền cho **{account.Email}**: Vai trò = `{account.Roles}`, Phạm vi ứng dụng = `{policy?.AppScope ?? appScope}`. Đã ghi nhận vào lịch sử RBAC bất biến (RbacChangeHistory).",
            Table: new CopilotTableData(
                Title: "Kết quả Phân quyền Tài khoản",
                Columns: ["Email", "Vai trò mới", "Phạm vi App", "Trạng thái", "Người thực hiện"],
                Rows:
                [
                    [account.Email, account.Roles, policy?.AppScope ?? appScope, account.Status, actor.Email ?? actor.UserId]
                ]),
            EntityCode: $"RBAC:{account.Email}",
            RawData: new { account, policy });
    }
}

public sealed class GrantOrDenyApiRuleTool(CopilotHubStore store) : IVinaCopilotTool
{
    public string Name => "grant_or_deny_api_rule";
    public string DisplayName => "Cấp hoặc Chặn Luật Gọi API Cụ thể (RBAC Rule)";
    public string Description => "Thêm đường dẫn API vào danh sách cho phép (AllowedApiPatterns) hoặc cấm (DeniedApiPatterns) của một tài khoản hoặc vai trò (Confirm-Before-Write).";
    public CopilotAccessMode AccessMode => CopilotAccessMode.Mutating;
    public IReadOnlyList<string> AllowedRoles => ["Admin", "SuperAdmin"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("subjectKey", "string", "Email người dùng hoặc tên Vai trò (VD: staff@vinacore.vn hoặc Staff)", true),
        new("action", "string", "grant (cấp quyền) hoặc deny (chặn)", true, ["grant", "deny"]),
        new("apiPattern", "string", "Mẫu đường dẫn API (VD: /api/v1/hr/payroll/*)", true),
        new("appCode", "string", "Phạm vi ứng dụng (tùy chọn)", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "chặn api", "cấp quyền api", "luật api", "quy tắc api", "cấm gọi", "deny api", "grant api", "chính sách api"
    ];

    public async Task<CopilotToolResult> ExecuteAsync(IReadOnlyDictionary<string, object?> arguments, CopilotActorContext actor, CancellationToken ct = default)
    {
        var query = arguments.TryGetValue("query", out var qv) ? qv?.ToString() ?? "" : "";
        var normQ = VinaVietnameseIntentRouter.Normalize(query);

        var email = CopilotPromptParser.ExtractEmail(arguments);
        var role = CopilotPromptParser.ExtractRole(arguments);
        var subjectType = email is not null ? "User" : "Role";
        var subjectKey = arguments.TryGetValue("subjectKey", out var sk) && !string.IsNullOrWhiteSpace(sk?.ToString())
            ? sk.ToString()!.Trim()
            : (email ?? role ?? "Staff");
        if (subjectKey.Contains('@')) subjectType = "User";

        var isDeny = (arguments.TryGetValue("action", out var act) && act?.ToString()?.Equals("deny", StringComparison.OrdinalIgnoreCase) == true)
            || normQ.Contains("chan") || normQ.Contains("cam") || normQ.Contains("deny");
        var apiPattern = CopilotPromptParser.ExtractRoute(arguments) ?? "/api/v1/hr/payroll/*";
        var appCode = CopilotPromptParser.ExtractAppCode(arguments);

        var existing = await store.FindPolicyBySubjectAsync(subjectType, subjectKey, ct);
        var allowed = SplitSet(existing?.AllowedApiPatterns ?? "/api/v1/*");
        var denied = SplitSet(existing?.DeniedApiPatterns ?? "");

        if (isDeny)
        {
            denied.Add(apiPattern);
            allowed.Remove(apiPattern);
        }
        else
        {
            allowed.Add(apiPattern);
            denied.Remove(apiPattern);
        }

        var nextAppScope = existing?.AppScope ?? (appCode ?? "*");
        if (!isDeny && !string.IsNullOrWhiteSpace(appCode) && nextAppScope != "*")
        {
            var scopes = SplitSet(nextAppScope);
            foreach (var a in appCode.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                scopes.Add(a);
            nextAppScope = string.Join(",", scopes);
        }

        var saved = await store.UpsertPolicyAsync(
            new UpsertRbacPolicyRequest(
                SubjectType: subjectType,
                SubjectKey: subjectKey,
                DisplayName: existing?.DisplayName ?? $"Chính sách {subjectType}: {subjectKey}",
                AppScope: nextAppScope,
                AllowedMethods: existing?.AllowedMethods ?? "GET,POST",
                AllowedApiPatterns: string.Join(",", allowed),
                DeniedApiPatterns: string.Join(",", denied),
                DailyQuota: existing?.DailyQuota ?? 200,
                RequireConfirmForWrites: existing?.RequireConfirmForWrites ?? true,
                IsSuspended: existing?.IsSuspended ?? false,
                SuspendReason: existing?.SuspendReason),
            actor.Email ?? actor.UserId,
            $"{(isDeny ? "Chặn" : "Cấp phép")} API `{apiPattern}` qua Copilot",
            ct);

        return new CopilotToolResult(
            Summary: $"Đã **{(isDeny ? "CHẶN (DENY)" : "CẤP QUYỀN (GRANT)")}** đường dẫn `{apiPattern}` cho **{saved.SubjectType}:{saved.SubjectKey}**.",
            EntityCode: saved.Id,
            RawData: saved);
    }

    private static HashSet<string> SplitSet(string csv) =>
        new(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
}

public sealed class SuspendUserChatbotAccessTool(BehaviorMonitorService monitor) : IVinaCopilotTool
{
    public string Name => "suspend_user_chatbot_access";
    public string DisplayName => "Khóa / Mở khóa Quyền Chatbot của Tài khoản";
    public string Description => "Đình chỉ ngay lập tức hoặc mở khóa quyền sử dụng Chatbot của một tài khoản có hành vi bất thường (Confirm-Before-Write).";
    public CopilotAccessMode AccessMode => CopilotAccessMode.Mutating;
    public IReadOnlyList<string> AllowedRoles => ["Admin", "SuperAdmin"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("email", "string", "Email tài khoản cần khóa hoặc mở khóa", true),
        new("suspend", "boolean", "true để khóa, false để mở khóa", false),
        new("reason", "string", "Lý do khóa / mở khóa", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "khóa quyền chatbot", "khóa tài khoản chatbot", "đình chỉ chatbot", "mở khóa chatbot",
        "suspend", "unsuspend", "tạm khóa chatbot", "khóa chatbot"
    ];

    public async Task<CopilotToolResult> ExecuteAsync(IReadOnlyDictionary<string, object?> arguments, CopilotActorContext actor, CancellationToken ct = default)
    {
        var email = CopilotPromptParser.ExtractEmail(arguments);
        if (string.IsNullOrWhiteSpace(email))
        {
            return new CopilotToolResult("Thiếu email tài khoản cần khóa/mở khóa quyền Chatbot.", EntityCode: "VALIDATION_ERROR");
        }

        var query = arguments.TryGetValue("query", out var qv) ? qv?.ToString() ?? "" : "";
        var normQ = VinaVietnameseIntentRouter.Normalize(query);
        var isUnsuspend = normQ.Contains("mo khoa") || normQ.Contains("unsuspend")
            || (arguments.TryGetValue("suspend", out var sv) && bool.TryParse(sv?.ToString(), out var b) && !b);

        var reason = arguments.TryGetValue("reason", out var rv) && !string.IsNullOrWhiteSpace(rv?.ToString())
            ? rv.ToString()!.Trim()
            : $"Đình chỉ qua Copilot Governance bởi {actor.Email ?? actor.UserId}";

        var account = isUnsuspend
            ? await monitor.UnsuspendUserAsync(email, actor.Email ?? actor.UserId, actor.IpAddress, ct)
            : await monitor.SuspendUserAsync(email, reason, actor.Email ?? actor.UserId, actor.IpAddress, ct);

        return new CopilotToolResult(
            Summary: isUnsuspend
                ? $"Đã **MỞ KHÓA** quyền sử dụng Chatbot cho tài khoản **{account.Email}**."
                : $"Đã **KHÓA KHẨN CẤP** quyền sử dụng Chatbot của tài khoản **{account.Email}** (Lý do: {account.SuspendReason}).",
            EntityCode: $"SUSPEND:{account.Email}",
            RawData: account);
    }
}

public sealed class CallRegisteredAppApiTool(
    CopilotHubStore store,
    RegistrySyncService registry,
    ChatbotRbacService rbac,
    BehaviorMonitorService monitor,
    IHttpClientFactory httpFactory) : IVinaCopilotTool
{
    public string Name => "call_registered_app_api";
    public string DisplayName => "Gọi API Đã Đăng Ký trên 39 App (Có RBAC & Trích dẫn)";
    public string Description => "Kiểm tra phân quyền RBAC + trạng thái đình chỉ, trích dẫn FunctionCitation, ghi sự kiện hành vi và gọi API GET tới ứng dụng đích bằng token của người dùng.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles => ["*"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("appCode", "string", "Mã ứng dụng đích trong 39 app (VD: MiniDMS, MiniCSKH)", true),
        new("routeTemplate", "string", "Đường dẫn API GET cần gọi (VD: /api/v1/tickets)", true)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
    [
        "gọi api ứng dụng", "thực thi api", "call api", "truy vấn app", "proxy api"
    ];

    public async Task<CopilotToolResult> ExecuteAsync(IReadOnlyDictionary<string, object?> arguments, CopilotActorContext actor, CancellationToken ct = default)
    {
        var appCode = CopilotPromptParser.ExtractAppCode(arguments) ?? "MiniCopilotHub";
        if (appCode.Contains(',')) appCode = appCode.Split(',')[0].Trim();
        var route = CopilotPromptParser.ExtractRoute(arguments);
        ApiEndpointCitationDto? resolvedCitation = null;
        if (string.IsNullOrWhiteSpace(route))
        {
            var q = arguments.TryGetValue("query", out var qv) ? qv?.ToString() : null;
            var hits = await registry.SearchCitationsAsync(q, appCode, limit: 5, ct);
            resolvedCitation = hits.Select(h => h.Endpoint).FirstOrDefault(e => e.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase))
                ?? hits.FirstOrDefault()?.Endpoint;
            route = resolvedCitation?.RouteTemplate ?? "/healthz";
        }
        var email = actor.Email ?? actor.UserId;
        var sw = Stopwatch.StartNew();

        // 1. Evaluate RBAC & suspension
        var eval = await rbac.EvaluateAccessAsync(new RbacEvaluateRequest(
            Email: email,
            Roles: actor.Roles,
            AppCode: appCode,
            HttpMethod: "GET",
            RouteTemplate: route), ct);

        if (!eval.Allowed)
        {
            await monitor.IngestEventAsync(new IngestBehaviorEventRequest(
                UserEmail: email,
                UserRoles: string.Join(",", actor.Roles),
                TenantId: actor.TenantId,
                AppCode: appCode,
                PromptText: $"call_registered_app_api GET {route}",
                TargetApi: route,
                HttpMethod: "GET",
                Outcome: "BlockedByRbac",
                RiskScore: null,
                AnomalyTag: null,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                IpAddress: actor.IpAddress), actor.IpAddress, ct);

            return new CopilotToolResult(
                Summary: $"Từ chối gọi API `{appCode} GET {route}`: {eval.Reason}",
                EntityCode: "RBAC_DENIED",
                RawData: eval);
        }

        // 2. Lookup citation & app target URL
        var citation = resolvedCitation ?? await store.FindEndpointByRouteAsync(appCode, "GET", route, ct);
        var app = await store.GetAppAsync(appCode, ct);
        var citeNote = citation is not null
            ? $"Trích dẫn tác dụng: {citation.FunctionCitation}"
            : "Chưa có trích dẫn chi tiết trong Registry.";

        string remoteStatus;
        string snippet;
        if (app is null)
        {
            remoteStatus = "APP_NOT_REGISTERED";
            snippet = $"Không tìm thấy URL gốc cho ứng dụng '{appCode}'.";
        }
        else
        {
            try
            {
                using var client = httpFactory.CreateClient("RegisteredAppProxy");
                client.Timeout = TimeSpan.FromSeconds(6);
                var url = $"{app.BaseUrl.TrimEnd('/')}/{(route.TrimStart('/'))}";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                var trusted = RegistrySyncService.IsTrustedHost(app.BaseUrl);
                if (trusted && !string.IsNullOrWhiteSpace(actor.AuthorizationHeader))
                    req.Headers.TryAddWithoutValidation("Authorization", actor.AuthorizationHeader);
                if (trusted && !string.IsNullOrWhiteSpace(actor.CookieHeader))
                    req.Headers.TryAddWithoutValidation("Cookie", actor.CookieHeader);

                using var resp = await client.SendAsync(req, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                remoteStatus = $"HTTP_{(int)resp.StatusCode}";
                snippet = body.Length > 600 ? body[..600] + "..." : body;
            }
            catch (Exception ex)
            {
                remoteStatus = "TARGET_SLEEPING";
                snippet = $"Ứng dụng đích {app.AppName} không phản hồi trong 6s ({ex.GetType().Name}).";
            }
        }

        sw.Stop();
        await monitor.IngestEventAsync(new IngestBehaviorEventRequest(
            UserEmail: email,
            UserRoles: string.Join(",", actor.Roles),
            TenantId: actor.TenantId,
            AppCode: appCode,
            PromptText: $"call_registered_app_api GET {route}",
            TargetApi: route,
            HttpMethod: "GET",
            Outcome: "Allowed",
            RiskScore: 10,
            AnomalyTag: null,
            LatencyMs: (int)sw.ElapsedMilliseconds,
            IpAddress: actor.IpAddress), actor.IpAddress, ct);

        return new CopilotToolResult(
            Summary: $"[{appCode}] `GET {route}` ({remoteStatus}) — {citeNote}\nKết quả: {snippet}",
            EntityCode: remoteStatus,
            RawData: new { appCode, route, remoteStatus, citation = citation?.FunctionCitation, responseSnippet = snippet });
    }
}
