using System.Text.Json;
using System.Text.RegularExpressions;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;

namespace MiniCopilotHub.Services;

public sealed class ChatbotRbacService(CopilotHubStore store)
{
    public async Task<RbacEvaluateResponse> EvaluateAccessAsync(RbacEvaluateRequest req, CancellationToken ct = default)
    {
        var method = (req.HttpMethod ?? "GET").Trim().ToUpperInvariant();
        var route = (req.RouteTemplate ?? "/").Trim();
        var appCode = (req.AppCode ?? "").Trim();
        var email = req.Email?.Trim().ToLowerInvariant();
        var isWrite = method is "POST" or "PUT" or "PATCH" or "DELETE";

        // 1. Check account-level suspension first
        ManagedAccountDto? account = null;
        if (!string.IsNullOrWhiteSpace(email))
        {
            account = await store.GetAccountAsync(email, ct);
            if (account?.IsChatbotSuspended == true)
            {
                return new RbacEvaluateResponse(
                    Allowed: false,
                    Reason: $"Tài khoản '{email}' đang bị đình chỉ quyền truy cập Chatbot: {account.SuspendReason ?? "Vi phạm chính sách an ninh"}.",
                    RequiresConfirmation: isWrite,
                    MatchedPolicyId: $"account-suspended:{email}",
                    RiskLevel: "Critical");
            }
        }

        // Resolve effective roles (explicit roles + managed account roles if any)
        var effectiveRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (req.Roles is not null)
        {
            foreach (var r in req.Roles.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                foreach (var part in r.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    effectiveRoles.Add(part);
                }
            }
        }
        if (account is not null && effectiveRoles.Count == 0)
        {
            foreach (var part in account.Roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                effectiveRoles.Add(part);
            }
        }
        if (effectiveRoles.Count == 0)
        {
            effectiveRoles.Add("Guest");
        }

        // Look up catalog endpoint metadata (for RiskLevel, RequiredRoles, RequiresConfirmation, Enabled)
        var endpoints = await store.ListEndpointsAsync(appCode: appCode, ct: ct);
        var matchedEndpoint = endpoints.FirstOrDefault(ep =>
            ep.HttpMethod.Equals(method, StringComparison.OrdinalIgnoreCase) &&
            RouteMatchesTemplate(route, ep.RouteTemplate));

        if (matchedEndpoint is not null && !matchedEndpoint.Enabled)
        {
            return new RbacEvaluateResponse(
                Allowed: false,
                Reason: $"API `{method} {matchedEndpoint.RouteTemplate}` ({matchedEndpoint.AppCode}) hiện đang bị tắt trong Registry.",
                RequiresConfirmation: matchedEndpoint.RequiresConfirmation,
                MatchedPolicyId: matchedEndpoint.Id,
                RiskLevel: matchedEndpoint.RiskLevel);
        }

        var riskLevel = matchedEndpoint?.RiskLevel ?? InferRiskLevel(method, route);
        var requiresConfirm = matchedEndpoint?.RequiresConfirmation ?? isWrite;

        // Gather matching policies: User policy has highest precedence, then Role policies
        var allPolicies = await store.ListPoliciesAsync(ct: ct);
        var userPolicies = string.IsNullOrWhiteSpace(email)
            ? []
            : allPolicies.Where(p =>
                p.SubjectType.Equals("User", StringComparison.OrdinalIgnoreCase) &&
                p.SubjectKey.Equals(email, StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var up in userPolicies)
        {
            if (up.IsSuspended)
            {
                return new RbacEvaluateResponse(
                    Allowed: false,
                    Reason: $"Chính sách người dùng '{up.SubjectKey}' đang bị đình chỉ: {up.SuspendReason ?? "Tạm khóa"}.",
                    RequiresConfirmation: true,
                    MatchedPolicyId: up.Id,
                    RiskLevel: "Critical");
            }
            if (ScopeContainsApp(up.AppScope, appCode) && MatchesAnyPattern(route, up.DeniedApiPatterns))
            {
                return new RbacEvaluateResponse(
                    Allowed: false,
                    Reason: $"Bị chặn bởi luật từ chối (Deny) trong chính sách người dùng '{up.DisplayName}'.",
                    RequiresConfirmation: requiresConfirm,
                    MatchedPolicyId: up.Id,
                    RiskLevel: riskLevel);
            }
        }

        var rolePolicies = allPolicies
            .Where(p => p.SubjectType.Equals("Role", StringComparison.OrdinalIgnoreCase) &&
                        effectiveRoles.Contains(p.SubjectKey))
            .ToList();

        var candidatePolicies = userPolicies.Concat(rolePolicies).ToList();
        if (candidatePolicies.Count == 0)
        {
            return new RbacEvaluateResponse(
                Allowed: false,
                Reason: $"Không tìm thấy chính sách RBAC hợp lệ cho vai trò [{string.Join(", ", effectiveRoles)}].",
                RequiresConfirmation: requiresConfirm,
                MatchedPolicyId: null,
                RiskLevel: riskLevel);
        }

        // Check endpoint required roles if registered (unless a user-specific allow policy explicitly grants it)
        var isAdmin = effectiveRoles.Contains("Admin") || effectiveRoles.Contains("SuperAdmin");
        var explicitUserAllow = userPolicies.FirstOrDefault(p =>
            ScopeContainsApp(p.AppScope, appCode) &&
            CsvContains(p.AllowedMethods, method) &&
            MatchesAnyPattern(route, p.AllowedApiPatterns) &&
            !MatchesAnyPattern(route, p.DeniedApiPatterns));

        if (explicitUserAllow is not null)
        {
            return new RbacEvaluateResponse(
                Allowed: true,
                Reason: $"Cho phép theo chính sách riêng của tài khoản '{explicitUserAllow.DisplayName}'.",
                RequiresConfirmation: requiresConfirm || (isWrite && explicitUserAllow.RequireConfirmForWrites),
                MatchedPolicyId: explicitUserAllow.Id,
                RiskLevel: riskLevel);
        }

        if (matchedEndpoint is not null && !isAdmin)
        {
            var reqRoles = SplitCsv(matchedEndpoint.RequiredRoles);
            if (reqRoles.Count > 0 && !reqRoles.Contains("*") && !reqRoles.Any(r => effectiveRoles.Contains(r)))
            {
                return new RbacEvaluateResponse(
                    Allowed: false,
                    Reason: $"Từ chối RBAC: API `{method} {matchedEndpoint.RouteTemplate}` yêu cầu vai trò [{matchedEndpoint.RequiredRoles}], tài khoản chỉ có [{string.Join(", ", effectiveRoles)}].",
                    RequiresConfirmation: requiresConfirm,
                    MatchedPolicyId: matchedEndpoint.Id,
                    RiskLevel: riskLevel);
            }
        }

        // Explicit Deny policies matching this AppScope take precedence over Allow policies
        var scopedDeny = candidatePolicies.FirstOrDefault(pol =>
            !pol.IsSuspended &&
            ScopeContainsApp(pol.AppScope, appCode) &&
            MatchesAnyPattern(route, pol.DeniedApiPatterns));
        if (scopedDeny is not null)
        {
            return new RbacEvaluateResponse(
                Allowed: false,
                Reason: $"Bị chặn bởi danh sách đường dẫn cấm (DeniedApiPatterns) của chính sách '{scopedDeny.DisplayName}'.",
                RequiresConfirmation: requiresConfirm,
                MatchedPolicyId: scopedDeny.Id,
                RiskLevel: riskLevel);
        }

        // Check role policies (any matching role policy that allows app + method + route)
        foreach (var pol in candidatePolicies)
        {
            if (pol.IsSuspended) continue;
            if (!ScopeContainsApp(pol.AppScope, appCode)) continue;
            if (!CsvContains(pol.AllowedMethods, method)) continue;
            if (!MatchesAnyPattern(route, pol.AllowedApiPatterns)) continue;

            return new RbacEvaluateResponse(
                Allowed: true,
                Reason: $"Được phép bởi chính sách '{pol.DisplayName}' ({pol.SubjectType}:{pol.SubjectKey}).",
                RequiresConfirmation: requiresConfirm || (isWrite && pol.RequireConfirmForWrites),
                MatchedPolicyId: pol.Id,
                RiskLevel: riskLevel);
        }

        return new RbacEvaluateResponse(
            Allowed: false,
            Reason: $"Từ chối RBAC: Vai trò [{string.Join(", ", effectiveRoles)}] không được cấp quyền `{method} {route}` trên ứng dụng '{appCode}'.",
            RequiresConfirmation: requiresConfirm,
            MatchedPolicyId: candidatePolicies.FirstOrDefault()?.Id,
            RiskLevel: riskLevel);
    }

    public async Task<(ManagedAccountDto Account, ChatbotRbacPolicyDto? Policy)> AssignAccountRoleAsync(
        string email,
        AssignAccountRoleRequest req,
        string actorEmail,
        string? ipAddress = null,
        CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var existing = await store.GetAccountAsync(normalizedEmail, ct);
        var beforeJson = existing is null ? "{}" : JsonSerializer.Serialize(existing);

        var nextRoles = string.IsNullOrWhiteSpace(req.Roles) ? "Staff" : req.Roles.Trim();
        var updatedAccount = existing is null
            ? new ManagedAccountDto(
                Email: normalizedEmail,
                FullName: normalizedEmail.Split('@')[0],
                Roles: nextRoles,
                TenantId: "VINACORE",
                Status: "Active",
                IsChatbotSuspended: false,
                SuspendReason: null,
                RiskScore: 10,
                Calls24h: 0,
                Denied24h: 0,
                LastActiveAtUtc: now)
            : existing with
            {
                Roles = nextRoles,
                LastActiveAtUtc = now
            };

        var savedAccount = await store.UpsertAccountAsync(updatedAccount, ct);

        ChatbotRbacPolicyDto? savedPolicy = null;
        if (!string.IsNullOrWhiteSpace(req.AppScope))
        {
            var isElevated = nextRoles.Contains("Admin", StringComparison.OrdinalIgnoreCase)
                || nextRoles.Contains("Manager", StringComparison.OrdinalIgnoreCase);
            var existingUserPol = await store.FindPolicyBySubjectAsync("User", normalizedEmail, ct);
            savedPolicy = await store.UpsertPolicyAsync(
                new UpsertRbacPolicyRequest(
                    SubjectType: "User",
                    SubjectKey: normalizedEmail,
                    DisplayName: $"Phân quyền riêng: {savedAccount.FullName} ({nextRoles})",
                    AppScope: req.AppScope.Trim(),
                    AllowedMethods: existingUserPol?.AllowedMethods ?? (isElevated ? "GET,POST,PUT" : "GET,POST"),
                    AllowedApiPatterns: existingUserPol?.AllowedApiPatterns ?? "/api/v1/*",
                    DeniedApiPatterns: existingUserPol?.DeniedApiPatterns ?? (nextRoles.Contains("Admin", StringComparison.OrdinalIgnoreCase) ? "" : "/api/v1/vault/*,/api/v1/hr/payroll/*"),
                    DailyQuota: existingUserPol?.DailyQuota ?? (isElevated ? 500 : 200),
                    RequireConfirmForWrites: true,
                    IsSuspended: savedAccount.IsChatbotSuspended,
                    SuspendReason: savedAccount.SuspendReason),
                actorEmail,
                req.Reason ?? $"Phân quyền vai trò [{nextRoles}] trên [{req.AppScope}]",
                ct);
        }

        await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
            Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
            ActorEmail: actorEmail,
            TargetSubject: $"Account:{normalizedEmail}",
            ActionType: "ASSIGN_ROLE",
            BeforeJson: beforeJson,
            AfterJson: JsonSerializer.Serialize(new { savedAccount.Email, savedAccount.Roles, appScope = req.AppScope }),
            Reason: string.IsNullOrWhiteSpace(req.Reason) ? $"Cập nhật vai trò thành {nextRoles}" : req.Reason.Trim(),
            CreatedAtUtc: now), ct);

        await store.AddBehaviorEventAsync(new UserBehaviorEventDto(
            Id: $"ev-{Guid.NewGuid().ToString("N")[..10]}",
            UserEmail: actorEmail,
            UserRoles: "Admin",
            TenantId: savedAccount.TenantId,
            AppCode: "MiniCopilotHub",
            PromptText: $"Phân quyền [{nextRoles}] phạm vi [{req.AppScope ?? "Mặc định"}] cho {normalizedEmail}",
            TargetApi: $"/api/v1/rbac/accounts/{normalizedEmail}/assign-role",
            HttpMethod: "POST",
            Outcome: "Allowed",
            RiskScore: 25,
            AnomalyTag: null,
            LatencyMs: 12,
            IpAddress: ipAddress,
            CreatedAtUtc: now), ct);

        return (savedAccount, savedPolicy);
    }

    private static List<string> SplitCsv(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static bool CsvContains(string csv, string target)
    {
        var items = SplitCsv(csv);
        return items.Contains("*") || items.Any(i => i.Equals(target, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ScopeContainsApp(string appScope, string appCode)
    {
        if (string.IsNullOrWhiteSpace(appCode)) return true;
        var items = SplitCsv(appScope);
        return items.Contains("*") || items.Any(i => i.Equals(appCode, StringComparison.OrdinalIgnoreCase));
    }

    public static bool MatchesAnyPattern(string route, string patternsCsv)
    {
        if (string.IsNullOrWhiteSpace(patternsCsv)) return false;
        foreach (var pat in SplitCsv(patternsCsv))
        {
            if (WildcardMatch(route, pat)) return true;
        }
        return false;
    }

    private static bool WildcardMatch(string input, string pattern)
    {
        if (pattern == "*") return true;
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase);
    }

    private static bool RouteMatchesTemplate(string actualRoute, string template)
    {
        var cleanActual = actualRoute.Split('?')[0].TrimEnd('/');
        var cleanTemplate = template.Split('?')[0].TrimEnd('/');
        if (cleanActual.Equals(cleanTemplate, StringComparison.OrdinalIgnoreCase)) return true;

        var regexPattern = "^" + Regex.Replace(Regex.Escape(cleanTemplate), @"\\\{[^}]+\\\}", "[^/]+") + "$";
        return Regex.IsMatch(cleanActual, regexPattern, RegexOptions.IgnoreCase);
    }

    private static string InferRiskLevel(string method, string route)
    {
        var lower = route.ToLowerInvariant();
        if (lower.Contains("payroll") || lower.Contains("vault") || lower.Contains("roles") || lower.Contains("suspend") || method == "DELETE")
            return "Critical";
        if (method is "POST" or "PUT" or "PATCH")
            return "Medium";
        return "Low";
    }
}
