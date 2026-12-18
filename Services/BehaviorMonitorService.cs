using System.Text.Json;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using VinaCore.Core.Excel;
using VinaCore.Core.Pdf;

namespace MiniCopilotHub.Services;

public sealed class BehaviorMonitorService(CopilotHubStore store)
{
    private static readonly string[] SensitiveRouteKeywords = ["payroll", "vault", "roles", "delete", "lock", "suspend", "sign/batch"];

    public async Task<(UserBehaviorEventDto Event, IReadOnlyList<BehaviorAlertDto> TriggeredAlerts)> IngestEventAsync(
        IngestBehaviorEventRequest req,
        string? fallbackIp = null,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var email = req.UserEmail.Trim().ToLowerInvariant();
        var roles = string.IsNullOrWhiteSpace(req.UserRoles) ? "Staff" : req.UserRoles.Trim();
        var targetApi = string.IsNullOrWhiteSpace(req.TargetApi) ? "/api/v1/copilot/chat" : req.TargetApi.Trim();
        var method = string.IsNullOrWhiteSpace(req.HttpMethod) ? "POST" : req.HttpMethod.Trim().ToUpperInvariant();
        var outcome = string.IsNullOrWhiteSpace(req.Outcome) ? "Allowed" : req.Outcome.Trim();
        var isAdmin = roles.Contains("Admin", StringComparison.OrdinalIgnoreCase)
            || roles.Contains("SuperAdmin", StringComparison.OrdinalIgnoreCase);

        var riskScore = req.RiskScore ?? (outcome switch
        {
            "BlockedSecurityGuard" => 95,
            "BlockedByRbac" => 55,
            "PendingConfirmation" => 25,
            _ => 10
        });
        var anomalyTag = req.AnomalyTag;

        var isSensitiveRoute = SensitiveRouteKeywords.Any(k => targetApi.Contains(k, StringComparison.OrdinalIgnoreCase))
            || method.Equals("DELETE", StringComparison.OrdinalIgnoreCase);

        if (isSensitiveRoute && !isAdmin)
        {
            riskScore = Math.Max(riskScore, 68);
            anomalyTag ??= "SENSITIVE_ROUTE_NON_ADMIN";
        }

        if (outcome.Equals("BlockedSecurityGuard", StringComparison.OrdinalIgnoreCase))
        {
            riskScore = Math.Max(riskScore, 95);
            anomalyTag = "SECURITY_GUARD_TRIGGERED";
        }

        var ev = new UserBehaviorEventDto(
            Id: $"ev-{Guid.NewGuid().ToString("N")[..10]}",
            UserEmail: email,
            UserRoles: roles,
            TenantId: string.IsNullOrWhiteSpace(req.TenantId) ? "VINACORE" : req.TenantId.Trim(),
            AppCode: string.IsNullOrWhiteSpace(req.AppCode) ? "MiniCopilotHub" : req.AppCode.Trim(),
            PromptText: req.PromptText.Trim(),
            TargetApi: targetApi,
            HttpMethod: method,
            Outcome: outcome,
            RiskScore: Math.Clamp(riskScore, 0, 100),
            AnomalyTag: anomalyTag,
            LatencyMs: Math.Max(0, req.LatencyMs ?? 15),
            IpAddress: req.IpAddress ?? fallbackIp,
            CreatedAtUtc: now);

        await store.AddBehaviorEventAsync(ev, ct);

        var alerts = new List<BehaviorAlertDto>();

        // Rule 1: BlockedSecurityGuard -> Critical alert (riskScore=95)
        if (outcome.Equals("BlockedSecurityGuard", StringComparison.OrdinalIgnoreCase))
        {
            var alert = new BehaviorAlertDto(
                Id: $"al-{Guid.NewGuid().ToString("N")[..10]}",
                Severity: "Critical",
                RuleCode: "SECURITY_GUARD_TRIGGERED",
                UserEmail: email,
                AppCode: ev.AppCode,
                Title: "Kích hoạt Tường lửa Bảo mật Copilot (Prompt Injection / SQLi)",
                Detail: $"Tài khoản {email} ({roles}) bị chặn bởi Security Guard khi gửi yêu cầu tới {method} {targetApi}.",
                Status: "Open",
                ResolvedBy: null,
                ResolvedAtUtc: null,
                CreatedAtUtc: now);
            await store.AddAlertAsync(alert, ct);
            alerts.Add(alert);
        }

        // Rule 2: >= 3 BlockedByRbac events by same userEmail in 10 minutes -> PRIVILEGE_PROBING (High, riskScore=80)
        if (outcome.Equals("BlockedByRbac", StringComparison.OrdinalIgnoreCase))
        {
            var recent403 = await store.CountRecentBlockedByRbacAsync(email, TimeSpan.FromMinutes(10), ct);
            if (recent403 >= 3)
            {
                ev = ev with { RiskScore = Math.Max(ev.RiskScore, 80), AnomalyTag = "PRIVILEGE_PROBING" };
                var alert = new BehaviorAlertDto(
                    Id: $"al-{Guid.NewGuid().ToString("N")[..10]}",
                    Severity: "High",
                    RuleCode: "PRIVILEGE_PROBING",
                    UserEmail: email,
                    AppCode: ev.AppCode,
                    Title: $"Phát hiện dò quét phân quyền ({recent403} lần 403 trong 10 phút)",
                    Detail: $"Tài khoản {email} ({roles}) có {recent403} lần bị chặn RBAC (403) trong 10 phút gần nhất. Đường dẫn mới nhất: {method} {targetApi}.",
                    Status: "Open",
                    ResolvedBy: null,
                    ResolvedAtUtc: null,
                    CreatedAtUtc: now);
                await store.AddAlertAsync(alert, ct);
                alerts.Add(alert);
            }
        }

        // Rule 3: Sensitive route accessed by non-Admin -> riskScore >= 65 + alert
        if (isSensitiveRoute && !isAdmin && !outcome.Equals("BlockedSecurityGuard", StringComparison.OrdinalIgnoreCase))
        {
            var alert = new BehaviorAlertDto(
                Id: $"al-{Guid.NewGuid().ToString("N")[..10]}",
                Severity: "High",
                RuleCode: "SENSITIVE_ROUTE_NON_ADMIN",
                UserEmail: email,
                AppCode: ev.AppCode,
                Title: $"Truy cập đường dẫn nhạy cảm từ tài khoản không phải Admin ({roles})",
                Detail: $"Tài khoản {email} ({roles}) tác động tới route nhạy cảm `{method} {targetApi}` trên {ev.AppCode} (Outcome: {outcome}, RiskScore: {ev.RiskScore}).",
                Status: "Open",
                ResolvedBy: null,
                ResolvedAtUtc: null,
                CreatedAtUtc: now);
            await store.AddAlertAsync(alert, ct);
            alerts.Add(alert);
        }

        // Update managed account risk profile & last active timestamp
        var acc = await store.GetAccountAsync(email, ct);
        if (acc is not null)
        {
            var updatedRisk = Math.Max(acc.RiskScore, ev.RiskScore);
            await store.UpsertAccountAsync(acc with
            {
                RiskScore = updatedRisk,
                Status = acc.IsChatbotSuspended ? "Suspended" : (updatedRisk >= 70 ? "Watchlist" : acc.Status),
                LastActiveAtUtc = now
            }, ct);
        }
        else
        {
            await store.UpsertAccountAsync(new ManagedAccountDto(
                Email: email,
                FullName: email.Split('@')[0],
                Roles: roles,
                TenantId: ev.TenantId,
                Status: ev.RiskScore >= 70 ? "Watchlist" : "Active",
                IsChatbotSuspended: false,
                SuspendReason: null,
                RiskScore: ev.RiskScore,
                Calls24h: 1,
                Denied24h: outcome is "BlockedByRbac" or "BlockedSecurityGuard" ? 1 : 0,
                LastActiveAtUtc: now), ct);
        }

        return (ev, alerts);
    }

    public async Task<ManagedAccountDto> SuspendUserAsync(
        string email,
        string? reason,
        string actorEmail,
        string? ipAddress = null,
        CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var safeReason = string.IsNullOrWhiteSpace(reason) ? "Đình chỉ quyền Chatbot theo yêu cầu quản trị viên" : reason.Trim();
        var existing = await store.GetAccountAsync(normalizedEmail, ct);
        var beforeJson = existing is null ? "{}" : JsonSerializer.Serialize(existing);

        var next = existing is null
            ? new ManagedAccountDto(normalizedEmail, normalizedEmail.Split('@')[0], "Staff", "VINACORE", "Suspended", true, safeReason, 90, 0, 0, now)
            : existing with
            {
                Status = "Suspended",
                IsChatbotSuspended = true,
                SuspendReason = safeReason,
                RiskScore = Math.Max(existing.RiskScore, 85),
                LastActiveAtUtc = now
            };

        var saved = await store.UpsertAccountAsync(next, ct);

        // Also mirror suspension onto User RBAC policy if one exists
        var userPol = await store.FindPolicyBySubjectAsync("User", normalizedEmail, ct);
        if (userPol is not null)
        {
            await store.UpdatePolicyAsync(userPol.Id, new UpsertRbacPolicyRequest(
                userPol.SubjectType, userPol.SubjectKey, userPol.DisplayName,
                userPol.AppScope, userPol.AllowedMethods, userPol.AllowedApiPatterns, userPol.DeniedApiPatterns,
                userPol.DailyQuota, userPol.RequireConfirmForWrites, true, safeReason), actorEmail, safeReason, ct);
        }

        await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
            Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
            ActorEmail: actorEmail,
            TargetSubject: $"User:{normalizedEmail}",
            ActionType: "SUSPEND_CHATBOT",
            BeforeJson: beforeJson,
            AfterJson: JsonSerializer.Serialize(new { saved.Email, saved.IsChatbotSuspended, saved.SuspendReason }),
            Reason: safeReason,
            CreatedAtUtc: now), ct);

        await store.AddBehaviorEventAsync(new UserBehaviorEventDto(
            Id: $"ev-{Guid.NewGuid().ToString("N")[..10]}",
            UserEmail: normalizedEmail,
            UserRoles: saved.Roles,
            TenantId: saved.TenantId,
            AppCode: "MiniCopilotHub",
            PromptText: $"[GOVERNANCE] Khóa quyền Chatbot bởi {actorEmail}: {safeReason}",
            TargetApi: $"/api/v1/monitor/users/{normalizedEmail}/suspend",
            HttpMethod: "POST",
            Outcome: "Suspended",
            RiskScore: 90,
            AnomalyTag: "USER_SUSPENDED",
            LatencyMs: 8,
            IpAddress: ipAddress,
            CreatedAtUtc: now), ct);

        return saved;
    }

    public async Task<ManagedAccountDto> UnsuspendUserAsync(
        string email,
        string actorEmail,
        string? ipAddress = null,
        CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var existing = await store.GetAccountAsync(normalizedEmail, ct);
        var beforeJson = existing is null ? "{}" : JsonSerializer.Serialize(existing);

        var next = existing is null
            ? new ManagedAccountDto(normalizedEmail, normalizedEmail.Split('@')[0], "Staff", "VINACORE", "Active", false, null, 20, 0, 0, now)
            : existing with
            {
                Status = "Active",
                IsChatbotSuspended = false,
                SuspendReason = null,
                RiskScore = Math.Min(existing.RiskScore, 40),
                LastActiveAtUtc = now
            };

        var saved = await store.UpsertAccountAsync(next, ct);

        var userPol = await store.FindPolicyBySubjectAsync("User", normalizedEmail, ct);
        if (userPol is not null)
        {
            await store.UpdatePolicyAsync(userPol.Id, new UpsertRbacPolicyRequest(
                userPol.SubjectType, userPol.SubjectKey, userPol.DisplayName,
                userPol.AppScope, userPol.AllowedMethods, userPol.AllowedApiPatterns, userPol.DeniedApiPatterns,
                userPol.DailyQuota, userPol.RequireConfirmForWrites, false, ""), actorEmail, "Mở khóa quyền sử dụng Chatbot", ct);
        }

        await store.AddRbacHistoryAsync(new RbacChangeHistoryDto(
            Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
            ActorEmail: actorEmail,
            TargetSubject: $"User:{normalizedEmail}",
            ActionType: "UNSUSPEND_CHATBOT",
            BeforeJson: beforeJson,
            AfterJson: JsonSerializer.Serialize(new { saved.Email, saved.IsChatbotSuspended }),
            Reason: "Mở khóa quyền sử dụng Chatbot",
            CreatedAtUtc: now), ct);

        await store.AddBehaviorEventAsync(new UserBehaviorEventDto(
            Id: $"ev-{Guid.NewGuid().ToString("N")[..10]}",
            UserEmail: normalizedEmail,
            UserRoles: saved.Roles,
            TenantId: saved.TenantId,
            AppCode: "MiniCopilotHub",
            PromptText: $"[GOVERNANCE] Mở khóa quyền Chatbot bởi {actorEmail}",
            TargetApi: $"/api/v1/monitor/users/{normalizedEmail}/unsuspend",
            HttpMethod: "POST",
            Outcome: "Allowed",
            RiskScore: 15,
            AnomalyTag: null,
            LatencyMs: 6,
            IpAddress: ipAddress,
            CreatedAtUtc: now), ct);

        return saved;
    }

    public async Task<byte[]> ExportAuditPdfAsync(
        string? userEmail = null,
        string? appCode = null,
        string? outcome = null,
        int? minRisk = null,
        CancellationToken ct = default)
    {
        var summary = await store.GetDashboardSummaryAsync(ct);
        var events = await store.ListBehaviorEventsAsync(userEmail, appCode, outcome, minRisk, limit: 200, ct: ct);

        var filterParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(userEmail)) filterParts.Add($"Email={userEmail.Trim()}");
        if (!string.IsNullOrWhiteSpace(appCode)) filterParts.Add($"App={appCode.Trim()}");
        if (!string.IsNullOrWhiteSpace(outcome)) filterParts.Add($"Outcome={outcome.Trim()}");
        if (minRisk.HasValue && minRisk.Value > 0) filterParts.Add($"MinRisk>={minRisk.Value}");

        var metaLines = new List<string>
        {
            $"Thời điểm xuất: {DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm} (GMT+7)",
            $"Tổng số ứng dụng: {summary.TotalApps} · Tổng số API có trích dẫn: {summary.TotalApis}",
            $"Cảnh báo mở: {summary.OpenAlerts} · Tài khoản bị khóa Chatbot: {summary.SuspendedUsers}"
        };
        if (filterParts.Count > 0)
        {
            metaLines.Add($"Bộ lọc áp dụng: {string.Join(" · ", filterParts)} ({events.Count} bản ghi)");
        }

        var req = new VinaPdfDocumentRequest
        {
            Title = "BÁO CÁO GIÁM SÁT HÀNH VI COPILOT & CẢNH BÁO AN NINH",
            Subtitle = "Trung tâm Điều phối & Quản trị AI Copilot Toàn Hệ sinh thái 39 Ứng dụng VinaCore",
            SystemName = "MiniCopilotHub · VinaCore Platform",
            DocumentCode = $"MCH-AUDIT-{DateTime.UtcNow.AddHours(7):yyyyMMdd}",
            Landscape = true,
            MetaLines = metaLines,
            Kpis =
            [
                new("Sự kiện 24h", summary.Events24h.ToString("N0")),
                new("Rủi ro cao (≥65)", summary.HighRiskEvents24h.ToString("N0")),
                new("Cảnh báo đang mở", summary.OpenAlerts.ToString("N0")),
                new("Tài khoản đình chỉ", summary.SuspendedUsers.ToString("N0"))
            ],
            Columns =
            [
                new("Thời gian (GMT+7)", 1.2),
                new("Tài khoản", 1.7),
                new("Ứng dụng", 1.1),
                new("Phương thức & API", 2.0),
                new("Kết quả", 1.2),
                new("Điểm rủi ro", 0.8, AlignRight: true),
                new("Thẻ bất thường", 1.5)
            ],
            Rows = events.Select(e => (IReadOnlyList<string>)
            [
                e.CreatedAtUtc.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM HH:mm:ss"),
                $"{e.UserEmail} ({e.UserRoles})",
                e.AppCode,
                $"{e.HttpMethod} {e.TargetApi}",
                e.Outcome,
                e.RiskScore.ToString(),
                e.AnomalyTag ?? "-"
            ]).ToList(),
            SignOff = new VinaPdfSignOff(
                LeftRole: "Chuyên viên Giám sát An ninh AI",
                LeftName: "VinaCore SOC / CopilotOps",
                RightRole: "Giám đốc Quản trị Hệ thống",
                RightName: "Quản trị viên Cấp cao (Admin)"),
            FooterNote = "MiniCopilotHub • Nhật ký kiểm toán hành vi AI tuân thủ NĐ 13/2023/NĐ-CP"
        };

        return VinaPdfWriter.Generate(req);
    }

    public async Task<byte[]> ExportAuditExcelAsync(
        string? userEmail = null,
        string? appCode = null,
        string? outcome = null,
        int? minRisk = null,
        CancellationToken ct = default)
    {
        var events = await store.ListBehaviorEventsAsync(userEmail, appCode, outcome, minRisk, limit: 500, ct: ct);
        var alerts = await store.ListAlertsAsync(limit: 200, ct: ct);
        if (!string.IsNullOrWhiteSpace(userEmail))
        {
            var emailNeedle = userEmail.Trim();
            alerts = alerts.Where(a => a.UserEmail.Contains(emailNeedle, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!string.IsNullOrWhiteSpace(appCode) && !appCode.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var appTarget = appCode.Trim();
            alerts = alerts.Where(a => a.AppCode.Equals(appTarget, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        var history = await store.ListRbacHistoryAsync(limit: 200, ct: ct);

        var sheetEvents = new VinaExcelSheet(
            Name: "HanhViNguoiDung",
            Title: "NHẬT KÝ HÀNH VI NGƯỜI DÙNG & LỜI GỌI API COPILOT",
            Subtitle: $"Xuất lúc {DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm} (GMT+7) — MiniCopilotHub",
            Columns:
            [
                new("Mã sự kiện", VinaExcelFormat.Text, 16),
                new("Thời gian UTC", VinaExcelFormat.DateTime, 20),
                new("Email người dùng", VinaExcelFormat.Text, 28),
                new("Vai trò", VinaExcelFormat.Text, 18),
                new("Ứng dụng", VinaExcelFormat.Text, 16),
                new("Phương thức", VinaExcelFormat.Text, 12),
                new("API đích", VinaExcelFormat.Text, 34),
                new("Kết quả", VinaExcelFormat.Text, 20),
                new("Điểm rủi ro", VinaExcelFormat.Integer, 14),
                new("Thẻ bất thường", VinaExcelFormat.Text, 26),
                new("Độ trễ (ms)", VinaExcelFormat.Integer, 14),
                new("Nội dung Prompt", VinaExcelFormat.Text, 44)
            ],
            Rows: events.Select(e => (IReadOnlyList<object?>)
            [
                e.Id, e.CreatedAtUtc, e.UserEmail, e.UserRoles, e.AppCode,
                e.HttpMethod, e.TargetApi, e.Outcome, e.RiskScore,
                e.AnomalyTag ?? "", e.LatencyMs, e.PromptText
            ]).ToList());

        var sheetAlerts = new VinaExcelSheet(
            Name: "CanhBaoBatThuong",
            Title: "CẢNH BÁO AN NINH & BẤT THƯỜNG HÀNH VI",
            Subtitle: "Tự động phát hiện bởi Real-Time Anomaly Engine",
            Columns:
            [
                new("Mã cảnh báo", VinaExcelFormat.Text, 16),
                new("Mức độ", VinaExcelFormat.Text, 12),
                new("Mã quy tắc", VinaExcelFormat.Text, 26),
                new("Tài khoản", VinaExcelFormat.Text, 28),
                new("Ứng dụng", VinaExcelFormat.Text, 16),
                new("Trạng thái", VinaExcelFormat.Text, 16),
                new("Tiêu đề", VinaExcelFormat.Text, 38),
                new("Chi tiết", VinaExcelFormat.Text, 50),
                new("Người xử lý", VinaExcelFormat.Text, 22),
                new("Thời gian tạo", VinaExcelFormat.DateTime, 20)
            ],
            Rows: alerts.Select(a => (IReadOnlyList<object?>)
            [
                a.Id, a.Severity, a.RuleCode, a.UserEmail, a.AppCode,
                a.Status, a.Title, a.Detail, a.ResolvedBy ?? "", a.CreatedAtUtc
            ]).ToList());

        var sheetHistory = new VinaExcelSheet(
            Name: "LichSuPhanQuyen",
            Title: "LỊCH SỬ THAY ĐỔI PHÂN QUYỀN RBAC BẤT BIẾN",
            Subtitle: "Audit Trail toàn bộ thao tác gán vai trò, sửa chính sách và khóa tài khoản",
            Columns:
            [
                new("Mã Audit", VinaExcelFormat.Text, 16),
                new("Thời gian", VinaExcelFormat.DateTime, 20),
                new("Người thực hiện", VinaExcelFormat.Text, 26),
                new("Đối tượng", VinaExcelFormat.Text, 28),
                new("Hành động", VinaExcelFormat.Text, 20),
                new("Lý do", VinaExcelFormat.Text, 44)
            ],
            Rows: history.Select(h => (IReadOnlyList<object?>)
            [
                h.Id, h.CreatedAtUtc, h.ActorEmail, h.TargetSubject, h.ActionType, h.Reason
            ]).ToList());

        return VinaExcelWriter.GenerateMultiSheet([sheetEvents, sheetAlerts, sheetHistory]);
    }
}
