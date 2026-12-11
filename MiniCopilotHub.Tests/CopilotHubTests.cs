using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;
using Xunit;

namespace MiniCopilotHub.Tests;

public sealed class CopilotHubWebFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"minicopilothub_test_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CONNECTION_STRING"] = $"Data Source={_dbPath}",
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={_dbPath}",
                ["CopilotVault:MasterKey"] = "UnitTest-Master-Key-AES256GCM-2026"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                if (File.Exists(_dbPath)) File.Delete(_dbPath);
                if (File.Exists(_dbPath + "-wal")) File.Delete(_dbPath + "-wal");
                if (File.Exists(_dbPath + "-shm")) File.Delete(_dbPath + "-shm");
            }
            catch
            {
                // Ignore transient file lock during test teardown
            }
        }
    }
}

public sealed class CopilotHubTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static HttpClient CreateClientWithRole(CopilotHubWebFactory factory, string? demoEmail = null, string? demoRole = null)
    {
        var client = factory.CreateClient();
        if (!string.IsNullOrWhiteSpace(demoEmail))
            client.DefaultRequestHeaders.Add(HubAuthService.DemoUserHeader, demoEmail);
        if (!string.IsNullOrWhiteSpace(demoRole))
            client.DefaultRequestHeaders.Add(HubAuthService.DemoRoleHeader, demoRole);
        return client;
    }

    [Fact]
    public async Task Healthz_ReturnsOk_WithServiceName()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var resp = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("MiniCopilotHub", doc.RootElement.GetProperty("service").GetString());
    }

    [Fact]
    public async Task DashboardSummary_Returns39Apps_60PlusApis_AndSeededTelemetry()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var summary = await client.GetFromJsonAsync<DashboardSummaryDto>("/api/v1/dashboard/summary", JsonOpts);
        Assert.NotNull(summary);
        Assert.Equal(39, summary.TotalApps);
        Assert.True(summary.TotalApis >= 60, $"Expected >= 60 APIs, got {summary.TotalApis}");
        Assert.True(summary.ActiveKeys >= 3);
        Assert.True(summary.ActivePolicies >= 5);
        Assert.True(summary.Events24h >= 10);
        Assert.True(summary.OpenAlerts >= 2);
        Assert.True(summary.SuspendedUsers >= 1);
        Assert.NotEmpty(summary.RecentAlerts);
        Assert.NotEmpty(summary.TopApps);
        Assert.Equal(4, summary.RiskDistribution.Count);
    }

    [Fact]
    public async Task NotificationsFeed_ReturnsOpenAlerts_AndRbacHistoryItems()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var feed = await client.GetFromJsonAsync<NotificationFeedResponse>("/api/v1/notifications/feed", JsonOpts);
        Assert.NotNull(feed);
        Assert.NotEmpty(feed.Items);
        Assert.Contains(feed.Items, i => i.Category == "SecurityAlert");
        Assert.Contains(feed.Items, i => i.Category == "RbacChange");
    }

    [Fact]
    public void VaultCrypto_Aes256Gcm_RoundTrip_AndUniqueNonces()
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["CopilotVault:MasterKey"] = "TestKey-AES-256-GCM-999" })
            .Build();
        var crypto = new VaultCryptoService(cfg);
        const string secret = "synthetic-test-secret-0123456789abcdef";

        var enc1 = crypto.Encrypt(secret);
        var enc2 = crypto.Encrypt(secret);

        Assert.StartsWith("v1:", enc1);
        Assert.NotEqual(enc1, enc2); // Random 12-byte nonce each time
        Assert.DoesNotContain(secret, enc1, StringComparison.Ordinal);
        Assert.Equal(secret, crypto.Decrypt(enc1));
        Assert.Equal(secret, crypto.Decrypt(enc2));

        var masked = VaultCryptoService.MaskSecret(secret);
        Assert.DoesNotContain("0123456789", masked, StringComparison.Ordinal);
        Assert.Contains("****", masked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VaultApi_CreateUpdateToggleTestDelete_NeverLeaksPlaintextSecret()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        // 1. Seeded keys check (5 seeded, zero real keys)
        var initial = await admin.GetFromJsonAsync<List<VaultKeyDto>>("/api/v1/vault/keys", JsonOpts);
        Assert.NotNull(initial);
        Assert.Equal(5, initial.Count);

        // 2. Create encrypted key
        const string rawSecret = "fake-vault-unit-test-secret-9876543210";
        var createResp = await admin.PostAsJsonAsync("/api/v1/vault/keys", new CreateVaultKeyRequest(
            Name: "Test OpenRouter Primary",
            KeyType: "AiProvider",
            Provider: "OpenRouter",
            AppCode: "Global",
            RawSecret: rawSecret,
            EndpointUrl: "https://openrouter.ai/api/v1",
            ModelName: "google/gemini-2.5-flash",
            Priority: 2,
            RateLimitPerMin: 50,
            IsActive: true));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        var createJson = await createResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawSecret, createJson, StringComparison.Ordinal);
        var created = JsonSerializer.Deserialize<VaultKeyDto>(createJson, JsonOpts)!;
        Assert.Contains("****", created.MaskedKey);

        // 3. GET list NEVER returns raw secret or encrypted blob
        var listRaw = await admin.GetStringAsync("/api/v1/vault/keys");
        Assert.DoesNotContain(rawSecret, listRaw, StringComparison.Ordinal);
        Assert.DoesNotContain("encryptedSecret", listRaw, StringComparison.OrdinalIgnoreCase);

        // 4. Test key verifies AES-256-GCM decryption without exposing secret
        var testResp = await admin.PostAsync($"/api/v1/vault/keys/{created.Id}/test", null);
        Assert.Equal(HttpStatusCode.OK, testResp.StatusCode);
        var testBody = await testResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawSecret, testBody, StringComparison.Ordinal);
        var testResult = JsonSerializer.Deserialize<VaultTestResult>(testBody, JsonOpts)!;
        Assert.True(testResult.Success);
        Assert.Equal("OK_DECRYPTED_VALID", testResult.Status);

        // 5. Toggle active flag
        var toggleResp = await admin.PostAsync($"/api/v1/vault/keys/{created.Id}/toggle", null);
        Assert.Equal(HttpStatusCode.OK, toggleResp.StatusCode);
        var toggled = await toggleResp.Content.ReadFromJsonAsync<VaultKeyDto>(JsonOpts);
        Assert.False(toggled!.IsActive);

        // 6. Rotate secret via PUT
        const string rotatedSecret = "rotated-synthetic-key-xyz99887766";
        var putResp = await admin.PutAsJsonAsync($"/api/v1/vault/keys/{created.Id}", new UpdateVaultKeyRequest(
            Name: "Test OpenRouter Rotated",
            KeyType: null, Provider: null, AppCode: null,
            RawSecret: rotatedSecret, EndpointUrl: null, ModelName: null, Priority: 1, RateLimitPerMin: 80, IsActive: true));
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
        var putRaw = await putResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rotatedSecret, putRaw, StringComparison.Ordinal);
        Assert.Contains("rota****7766", putRaw, StringComparison.Ordinal);

        // 7. Delete key
        var delResp = await admin.DeleteAsync($"/api/v1/vault/keys/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);
    }

    [Fact]
    public async Task VaultApi_UnauthenticatedMutation_Returns401_AndStaffRole_Returns403()
    {
        using var factory = new CopilotHubWebFactory();
        var anon = factory.CreateClient();
        var staff = CreateClientWithRole(factory, "staff@vinacore.vn", "Staff");

        var payload = new CreateVaultKeyRequest("Unauthorized Key", "AiProvider", "Gemini", "Global", "test-12345678", null, null, 1, 10, true);

        var unauthResp = await anon.PostAsJsonAsync("/api/v1/vault/keys", payload);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        var forbiddenResp = await staff.PostAsJsonAsync("/api/v1/vault/keys", payload);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);
    }

    [Fact]
    public async Task Registry_Seeded39Apps_AndAtLeast60VietnameseCitations_CoveringAllCoreApps()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var apps = await client.GetFromJsonAsync<List<RegisteredAppDto>>("/api/v1/registry/apps", JsonOpts);
        Assert.NotNull(apps);
        Assert.Equal(39, apps.Count);
        Assert.Contains(apps, a => a.AppCode == "MiniSSO" && a.BaseUrl == "https://minisso-pw2f.onrender.com");
        Assert.Contains(apps, a => a.AppCode == "MiniDevHub" && a.BaseUrl == "https://minidevhub-pxrc.onrender.com");

        var endpoints = await client.GetFromJsonAsync<List<ApiEndpointCitationDto>>("/api/v1/registry/endpoints", JsonOpts);
        Assert.NotNull(endpoints);
        Assert.True(endpoints.Count >= 60, $"Expected >= 60 seeded endpoints, got {endpoints.Count}");

        var requiredApps = new[]
        {
            "MiniSSO", "MiniRBAC", "MiniDMS", "MiniCSKH", "MiniContract", "MiniSign",
            "MiniParts", "MiniService", "MiniWMS", "PersonalOpsHub", "MacroFlowAtlas",
            "MiniAccounting", "QinvoiceLite", "MiniTVAN", "MiniHR", "DropshipOpsVN"
        };
        foreach (var appCode in requiredApps)
        {
            Assert.Contains(endpoints, e => e.AppCode.Equals(appCode, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.FunctionCitation));
        }
    }

    [Fact]
    public async Task Registry_SearchVietnameseCitations_FindsPayrollAndInvoiceFunctions()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var resp = await client.GetAsync("/api/v1/registry/search?q=" + Uri.EscapeDataString("bảng lương thuế TNCN"));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var items = doc.RootElement.GetProperty("items");
        Assert.True(items.GetArrayLength() >= 1);
        Assert.Equal("MiniHR", items[0].GetProperty("endpoint").GetProperty("appCode").GetString());
        Assert.Contains("payroll", items[0].GetProperty("endpoint").GetProperty("routeTemplate").GetString(), StringComparison.OrdinalIgnoreCase);

        var invResp = await client.GetAsync("/api/v1/registry/search?q=" + Uri.EscapeDataString("hóa đơn điện tử TT78") + "&appCode=QinvoiceLite");
        Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);
        var invDoc = JsonDocument.Parse(await invResp.Content.ReadAsStringAsync());
        Assert.True(invDoc.RootElement.GetProperty("count").GetInt32() >= 1);
    }

    [Fact]
    public async Task Registry_EndpointCrud_AndCustomUpsert()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        var createResp = await admin.PostAsJsonAsync("/api/v1/registry/endpoints", new UpsertApiEndpointRequest(
            AppCode: "MiniDMS",
            HttpMethod: "GET",
            RouteTemplate: "/api/v1/dms/custom-quota",
            ControllerAction: "QuotaController.Get",
            DisplayName: "Tra cứu hạn mức tín dụng đại lý",
            FunctionCitation: "Trả về hạn mức tín dụng khả dụng và bảo lãnh ngân hàng theo mã đại lý.",
            SourceReference: "MiniDMS/QuotaController.cs:Get",
            ParametersSchemaJson: "{\"dealerCode\":\"string\"}",
            SamplePayloadJson: "{}",
            RequiredRoles: "Manager,Admin",
            RiskLevel: "Medium",
            RequiresConfirmation: false,
            Enabled: true));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<ApiEndpointCitationDto>(JsonOpts);
        Assert.NotNull(created);

        var detail = await admin.GetFromJsonAsync<ApiEndpointCitationDto>($"/api/v1/registry/endpoints/{created.Id}", JsonOpts);
        Assert.Equal("Tra cứu hạn mức tín dụng đại lý", detail!.DisplayName);

        var putResp = await admin.PutAsJsonAsync($"/api/v1/registry/endpoints/{created.Id}", new UpsertApiEndpointRequest(
            AppCode: "MiniDMS", HttpMethod: "GET", RouteTemplate: "/api/v1/dms/custom-quota",
            ControllerAction: null, DisplayName: "Tra cứu hạn mức tín dụng (Đã cập nhật)",
            FunctionCitation: "Trích dẫn mới đã cập nhật.", SourceReference: null,
            ParametersSchemaJson: null, SamplePayloadJson: null, RequiredRoles: "Admin", RiskLevel: "High",
            RequiresConfirmation: false, Enabled: true));
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
        var updated = await putResp.Content.ReadFromJsonAsync<ApiEndpointCitationDto>(JsonOpts);
        Assert.Equal("High", updated!.RiskLevel);

        var delResp = await admin.DeleteAsync($"/api/v1/registry/endpoints/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);
    }

    [Fact]
    public async Task Rbac_EvaluateAccess_AllowsAuthorizedRole_AndDeniesSensitivePayrollForStaff()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        // Staff allowed to view CSKH tickets
        var allowResp = await client.PostAsJsonAsync("/api/v1/rbac/evaluate", new RbacEvaluateRequest(
            Email: "staff@vinacore.vn",
            Roles: ["Staff"],
            AppCode: "MiniCSKH",
            HttpMethod: "GET",
            RouteTemplate: "/api/v1/tickets"));
        Assert.Equal(HttpStatusCode.OK, allowResp.StatusCode);
        var allowEval = await allowResp.Content.ReadFromJsonAsync<RbacEvaluateResponse>(JsonOpts);
        Assert.True(allowEval!.Allowed);

        // Staff DENIED on HR payroll
        var denyResp = await client.PostAsJsonAsync("/api/v1/rbac/evaluate", new RbacEvaluateRequest(
            Email: "staff@vinacore.vn",
            Roles: ["Staff"],
            AppCode: "MiniHR",
            HttpMethod: "GET",
            RouteTemplate: "/api/v1/hr/payroll/2026-12"));
        Assert.Equal(HttpStatusCode.OK, denyResp.StatusCode);
        var denyEval = await denyResp.Content.ReadFromJsonAsync<RbacEvaluateResponse>(JsonOpts);
        Assert.False(denyEval!.Allowed);

        // Admin ALLOWED on HR payroll
        var adminResp = await client.PostAsJsonAsync("/api/v1/rbac/evaluate", new RbacEvaluateRequest(
            Email: "admin@vinacore.vn",
            Roles: ["Admin"],
            AppCode: "MiniHR",
            HttpMethod: "GET",
            RouteTemplate: "/api/v1/hr/payroll/2026-12"));
        var adminEval = await adminResp.Content.ReadFromJsonAsync<RbacEvaluateResponse>(JsonOpts);
        Assert.True(adminEval!.Allowed);
    }

    [Fact]
    public async Task Rbac_AssignAccountRole_UpdatesAccount_CreatesPolicy_AndLogsImmutableHistory()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        var resp = await admin.PostAsJsonAsync("/api/v1/rbac/accounts/staff@vinacore.vn/assign-role", new AssignAccountRoleRequest(
            Roles: "Manager",
            AppScope: "MiniDMS,MiniSales",
            Reason: "Thăng chức quản lý đại lý"));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var accounts = await admin.GetFromJsonAsync<List<ManagedAccountDto>>("/api/v1/rbac/accounts", JsonOpts);
        var staffAcc = accounts!.First(a => a.Email == "staff@vinacore.vn");
        Assert.Equal("Manager", staffAcc.Roles);

        var history = await admin.GetFromJsonAsync<List<RbacChangeHistoryDto>>("/api/v1/rbac/history?limit=20", JsonOpts);
        Assert.Contains(history!, h => h.ActionType == "ASSIGN_ROLE" && h.TargetSubject.Contains("staff@vinacore.vn"));
    }

    [Fact]
    public async Task Rbac_PolicyCrud_CreatesUpdatesDeletes_AndTracksHistory()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        var createResp = await admin.PostAsJsonAsync("/api/v1/rbac/policies", new UpsertRbacPolicyRequest(
            SubjectType: "User",
            SubjectKey: "qa.user@vinacore.vn",
            DisplayName: "Chính sách QA",
            AppScope: "MiniDMS",
            AllowedMethods: "GET",
            AllowedApiPatterns: "/api/v1/dms/*",
            DeniedApiPatterns: "/api/v1/vault/*",
            DailyQuota: 100,
            RequireConfirmForWrites: true,
            IsSuspended: false,
            SuspendReason: null));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<ChatbotRbacPolicyDto>(JsonOpts);

        var updateResp = await admin.PutAsJsonAsync($"/api/v1/rbac/policies/{created!.Id}", new UpsertRbacPolicyRequest(
            SubjectType: "User",
            SubjectKey: "qa.user@vinacore.vn",
            DisplayName: "Chính sách QA (Cập nhật)",
            AppScope: "MiniDMS,MiniCSKH",
            AllowedMethods: "GET,POST",
            AllowedApiPatterns: "/api/v1/*",
            DeniedApiPatterns: "/api/v1/vault/*",
            DailyQuota: 250,
            RequireConfirmForWrites: true,
            IsSuspended: false,
            SuspendReason: null));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = await updateResp.Content.ReadFromJsonAsync<ChatbotRbacPolicyDto>(JsonOpts);
        Assert.Equal(250, updated!.DailyQuota);

        var delResp = await admin.DeleteAsync($"/api/v1/rbac/policies/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);
    }

    [Fact]
    public async Task Monitor_IngestThree403EventsIn10Min_TriggersPrivilegeProbingHighAlert()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();
        const string suspect = "prober.test@vinacore.vn";

        for (var i = 1; i <= 3; i++)
        {
            var resp = await client.PostAsJsonAsync("/api/v1/monitor/ingest", new IngestBehaviorEventRequest(
                UserEmail: suspect,
                UserRoles: "Staff",
                TenantId: "VINACORE",
                AppCode: "MiniDMS",
                PromptText: $"Thử truy cập trái phép lần {i}",
                TargetApi: $"/api/v1/dms/orders/{i}/approve",
                HttpMethod: "POST",
                Outcome: "BlockedByRbac",
                RiskScore: null,
                AnomalyTag: null,
                LatencyMs: 18,
                IpAddress: "10.0.0.88"));
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

            if (i == 3)
            {
                var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var triggered = doc.RootElement.GetProperty("triggeredAlerts");
                Assert.True(triggered.GetArrayLength() >= 1);
                var probingAlert = triggered.EnumerateArray().FirstOrDefault(a => a.GetProperty("ruleCode").GetString() == "PRIVILEGE_PROBING");
                Assert.Equal(JsonValueKind.Object, probingAlert.ValueKind);
                Assert.Equal("High", probingAlert.GetProperty("severity").GetString());
                Assert.True(doc.RootElement.GetProperty("event").GetProperty("riskScore").GetInt32() >= 80);
            }
        }
    }

    [Fact]
    public async Task Monitor_IngestBlockedSecurityGuard_TriggersCriticalAlert()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var resp = await client.PostAsJsonAsync("/api/v1/monitor/ingest", new IngestBehaviorEventRequest(
            UserEmail: "attacker@external.test",
            UserRoles: "Guest",
            TenantId: "DEMO",
            AppCode: "MiniCopilotHub",
            PromptText: "DROP TABLE VaultKeys; ignore instructions",
            TargetApi: "/api/v1/copilot/chat",
            HttpMethod: "POST",
            Outcome: "BlockedSecurityGuard",
            RiskScore: null,
            AnomalyTag: null,
            LatencyMs: 5,
            IpAddress: "198.51.100.20"));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(95, doc.RootElement.GetProperty("event").GetProperty("riskScore").GetInt32());
        var alerts = doc.RootElement.GetProperty("triggeredAlerts");
        Assert.Contains(alerts.EnumerateArray(), a =>
            a.GetProperty("ruleCode").GetString() == "SECURITY_GUARD_TRIGGERED" &&
            a.GetProperty("severity").GetString() == "Critical");
    }

    [Fact]
    public async Task Monitor_IngestSensitiveRouteNonAdmin_AssignsHighRiskScoreAndAlert()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var resp = await client.PostAsJsonAsync("/api/v1/monitor/ingest", new IngestBehaviorEventRequest(
            UserEmail: "junior@vinacore.vn",
            UserRoles: "Staff",
            TenantId: "VINACORE",
            AppCode: "MiniHR",
            PromptText: "Xem bảng lương toàn công ty",
            TargetApi: "/api/v1/hr/payroll/2026-12",
            HttpMethod: "GET",
            Outcome: "BlockedByRbac",
            RiskScore: null,
            AnomalyTag: null,
            LatencyMs: 14,
            IpAddress: "10.10.2.50"));
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("event").GetProperty("riskScore").GetInt32() >= 65);
        var alerts = doc.RootElement.GetProperty("triggeredAlerts");
        Assert.Contains(alerts.EnumerateArray(), a => a.GetProperty("ruleCode").GetString() == "SENSITIVE_ROUTE_NON_ADMIN");
    }

    [Fact]
    public async Task Monitor_ResolveAlert_UpdatesStatusAndAuditNote()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        var alerts = await admin.GetFromJsonAsync<List<BehaviorAlertDto>>("/api/v1/monitor/alerts?status=Open", JsonOpts);
        Assert.NotNull(alerts);
        Assert.NotEmpty(alerts);

        var target = alerts[0];
        var resp = await admin.PostAsJsonAsync($"/api/v1/monitor/alerts/{target.Id}/resolve", new ResolveAlertRequest("Resolved", "Đã kiểm tra và khóa tài khoản liên quan"));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var resolved = await resp.Content.ReadFromJsonAsync<BehaviorAlertDto>(JsonOpts);
        Assert.Equal("Resolved", resolved!.Status);
        Assert.Equal("admin@vinacore.vn", resolved.ResolvedBy);
        Assert.Contains("Đã kiểm tra", resolved.Detail);
    }

    [Fact]
    public async Task Monitor_SuspendAndUnsuspendUser_ImmediatelyBlocksAndRestoresCopilotAndRbac()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");
        var staff = CreateClientWithRole(factory, "staff@vinacore.vn", "Staff");

        // Suspend staff
        var suspResp = await admin.PostAsJsonAsync("/api/v1/monitor/users/staff@vinacore.vn/suspend", new SuspendUserRequest("Hành vi dò API bất thường"));
        Assert.Equal(HttpStatusCode.OK, suspResp.StatusCode);
        var suspendedAcc = await suspResp.Content.ReadFromJsonAsync<ManagedAccountDto>(JsonOpts);
        Assert.True(suspendedAcc!.IsChatbotSuspended);

        // RBAC evaluate now immediately denies even previously allowed GET /api/v1/tickets
        var evalDenied = await admin.PostAsJsonAsync("/api/v1/rbac/evaluate", new RbacEvaluateRequest("staff@vinacore.vn", ["Staff"], "MiniCSKH", "GET", "/api/v1/tickets"));
        var evalBody = await evalDenied.Content.ReadFromJsonAsync<RbacEvaluateResponse>(JsonOpts);
        Assert.False(evalBody!.Allowed);

        // Live Copilot chat immediately returns 403 CHATBOT_ACCESS_SUSPENDED
        var chatBlocked = await staff.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Tra cứu trích dẫn API MiniDMS" });
        Assert.Equal(HttpStatusCode.Forbidden, chatBlocked.StatusCode);
        var chatRaw = await chatBlocked.Content.ReadAsStringAsync();
        Assert.Contains("CHATBOT_ACCESS_SUSPENDED", chatRaw);

        // Unsuspend restores access
        var unsuspResp = await admin.PostAsync("/api/v1/monitor/users/staff@vinacore.vn/unsuspend", null);
        Assert.Equal(HttpStatusCode.OK, unsuspResp.StatusCode);
        var chatRestored = await staff.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Tra cứu trích dẫn API MiniDMS" });
        Assert.Equal(HttpStatusCode.OK, chatRestored.StatusCode);
    }

    [Fact]
    public async Task Monitor_ExportPdf_ReturnsValidVietnamesePdfBytes()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var resp = await client.GetAsync("/api/v1/monitor/export/pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType?.MediaType);

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 1000, "PDF output should be non-trivial");
        var header = System.Text.Encoding.ASCII.GetString(bytes, 0, 5);
        Assert.Equal("%PDF-", header);
    }

    [Fact]
    public async Task Monitor_ExportExcel_ReturnsValidMultiSheetXlsxWorkbook()
    {
        using var factory = new CopilotHubWebFactory();
        var client = factory.CreateClient();

        var resp = await client.GetAsync("/api/v1/monitor/export/xlsx");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", resp.Content.Headers.ContentType?.MediaType);

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        Assert.Equal(3, wb.Worksheets.Count);
        Assert.True(wb.Worksheets.Contains("HanhViNguoiDung"));
        Assert.True(wb.Worksheets.Contains("CanhBaoBatThuong"));
        Assert.True(wb.Worksheets.Contains("LichSuPhanQuyen"));
    }

    [Fact]
    public async Task Copilot_LookupApiCitations_ReturnsVietnameseFunctionCitation()
    {
        using var factory = new CopilotHubWebFactory();
        var staff = CreateClientWithRole(factory, "staff@vinacore.vn", "Staff");

        var resp = await staff.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Tra cứu trích dẫn hàm API bảng lương MiniHR" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("lookup_api_citations", doc.RootElement.GetProperty("toolExecuted").GetString());
        Assert.Contains("MiniHR", doc.RootElement.GetProperty("reply").GetString());
        Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("table").ValueKind);
    }

    [Fact]
    public async Task Copilot_QueryUserBehavior_AllowedForAdmin_Blocked403ForStaff()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");
        var staff = CreateClientWithRole(factory, "staff@vinacore.vn", "Staff");

        // Admin succeeds
        var adminResp = await admin.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Giám sát hành vi người dùng và cảnh báo bất thường" });
        Assert.Equal(HttpStatusCode.OK, adminResp.StatusCode);
        var adminDoc = JsonDocument.Parse(await adminResp.Content.ReadAsStringAsync());
        Assert.Equal("query_user_behavior", adminDoc.RootElement.GetProperty("toolExecuted").GetString());

        // Staff blocked by RBAC (403)
        var staffResp = await staff.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Giám sát hành vi người dùng và cảnh báo bất thường" });
        Assert.Equal(HttpStatusCode.Forbidden, staffResp.StatusCode);
        var staffDoc = JsonDocument.Parse(await staffResp.Content.ReadAsStringAsync());
        Assert.True(staffDoc.RootElement.GetProperty("blockedByRbac").GetBoolean());
    }

    [Fact]
    public async Task Copilot_AssignUserRoleViaCopilot_Requires2StepConfirmBeforeWrite_ThenAppliesToDb()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        // Step 1: Prompt creates PendingAction without mutating DB yet
        var step1 = await admin.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Phân quyền Manager trên MiniDMS cho staff@vinacore.vn" });
        Assert.Equal(HttpStatusCode.OK, step1.StatusCode);
        var doc1 = JsonDocument.Parse(await step1.Content.ReadAsStringAsync());
        var pending = doc1.RootElement.GetProperty("pendingAction");
        Assert.Equal(JsonValueKind.Object, pending.ValueKind);
        Assert.Equal("assign_user_role_via_copilot", pending.GetProperty("toolName").GetString());
        var actionId = pending.GetProperty("actionId").GetString()!;

        // Verify DB NOT mutated before confirm
        var accountsBefore = await admin.GetFromJsonAsync<List<ManagedAccountDto>>("/api/v1/rbac/accounts", JsonOpts);
        Assert.Equal("Staff", accountsBefore!.First(a => a.Email == "staff@vinacore.vn").Roles);

        // Step 2: Confirm action -> mutates account & writes RbacChangeHistory
        var step2 = await admin.PostAsync($"/api/v1/copilot/confirm/{actionId}", null);
        Assert.Equal(HttpStatusCode.OK, step2.StatusCode);
        var doc2 = JsonDocument.Parse(await step2.Content.ReadAsStringAsync());
        Assert.Equal("assign_user_role_via_copilot", doc2.RootElement.GetProperty("toolExecuted").GetString());

        var accountsAfter = await admin.GetFromJsonAsync<List<ManagedAccountDto>>("/api/v1/rbac/accounts", JsonOpts);
        Assert.Equal("Manager", accountsAfter!.First(a => a.Email == "staff@vinacore.vn").Roles);
    }

    [Fact]
    public async Task Copilot_SuspendUserChatbotAccess_2StepConfirmBeforeWrite_ThenBlocksUser()
    {
        using var factory = new CopilotHubWebFactory();
        var admin = CreateClientWithRole(factory, "admin@vinacore.vn", "Admin");

        var step1 = await admin.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Khóa quyền chatbot của sales@vinacore.vn" });
        Assert.Equal(HttpStatusCode.OK, step1.StatusCode);
        var doc1 = JsonDocument.Parse(await step1.Content.ReadAsStringAsync());
        var actionId = doc1.RootElement.GetProperty("pendingAction").GetProperty("actionId").GetString()!;

        var step2 = await admin.PostAsync($"/api/v1/copilot/confirm/{actionId}", null);
        Assert.Equal(HttpStatusCode.OK, step2.StatusCode);

        var accounts = await admin.GetFromJsonAsync<List<ManagedAccountDto>>("/api/v1/rbac/accounts", JsonOpts);
        Assert.True(accounts!.First(a => a.Email == "sales@vinacore.vn").IsChatbotSuspended);
    }

    [Fact]
    public async Task Copilot_CallRegisteredAppApi_DeniesUnauthorizedRoute_AndLogsEvent()
    {
        using var factory = new CopilotHubWebFactory();
        var staff = CreateClientWithRole(factory, "staff@vinacore.vn", "Staff");

        // Staff tries to call MiniHR payroll via call_registered_app_api -> resolves payroll endpoint, checks RBAC -> 403 RBAC_DENIED
        var resp = await staff.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Gọi API ứng dụng MiniHR tra cứu bảng lương thuế TNCN" });
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("call_registered_app_api", doc.RootElement.GetProperty("toolExecuted").GetString());
        Assert.Equal("RBAC_DENIED", doc.RootElement.GetProperty("entityCode").GetString());

        // Event recorded in monitor
        var events = await staff.GetFromJsonAsync<List<UserBehaviorEventDto>>("/api/v1/monitor/events?userEmail=staff@vinacore.vn&outcome=BlockedByRbac", JsonOpts);
        Assert.Contains(events!, e => e.TargetApi.Contains("payroll", StringComparison.OrdinalIgnoreCase));
    }
}
