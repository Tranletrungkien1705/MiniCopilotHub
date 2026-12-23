using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;
using VinaCore.Core.Data;

namespace MiniCopilotHub.Data;

public sealed class CopilotHubStore : IAsyncDisposable
{
    private readonly VinaDbConnectionPool _pool;
    private readonly VaultCryptoService _crypto;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private readonly string _connectionString;
    private bool _ready;

    public CopilotHubStore(string connectionString, VaultCryptoService crypto)
    {
        _pool = new VinaDbConnectionPool(connectionString);
        _connectionString = connectionString;
        _crypto = crypto;
    }

    public async Task EnsureSchemaAndSeedAsync(CancellationToken ct = default)
    {
        if (_ready) return;
        await _schemaGate.WaitAsync(ct);
        try
        {
            if (_ready) return;
            // Hai tiến trình khởi động cùng lúc (rolling deploy) phải lần lượt tạo bảng và nạp dữ liệu
            await using var startupLock = await VinaCore.Core.Data.VinaSafeMigrator.LockStartupAsync(_connectionString, "minicopilothub", ct);
            await _pool.ExecuteAsync(async conn =>
            {
                const string ddl = """
                    CREATE TABLE IF NOT EXISTS "VaultKeys" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "Name" VARCHAR(200) NOT NULL,
                        "KeyType" VARCHAR(32) NOT NULL,
                        "Provider" VARCHAR(64) NOT NULL,
                        "AppCode" VARCHAR(64) NOT NULL,
                        "EncryptedSecret" TEXT NOT NULL,
                        "MaskedKey" VARCHAR(128) NOT NULL,
                        "EndpointUrl" VARCHAR(512),
                        "ModelName" VARCHAR(128),
                        "Priority" INTEGER NOT NULL,
                        "RateLimitPerMin" INTEGER NOT NULL,
                        "IsActive" INTEGER NOT NULL,
                        "Status" VARCHAR(64) NOT NULL,
                        "LastTestedAtUtc" VARCHAR(64),
                        "LastTestStatus" VARCHAR(128),
                        "RotatedAtUtc" VARCHAR(64),
                        "UpdatedBy" VARCHAR(128) NOT NULL,
                        "UpdatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS "RegisteredApps" (
                        "AppCode" VARCHAR(64) PRIMARY KEY,
                        "AppName" VARCHAR(160) NOT NULL,
                        "Category" VARCHAR(128) NOT NULL,
                        "BaseUrl" VARCHAR(512) NOT NULL,
                        "SyncStatus" VARCHAR(64) NOT NULL,
                        "LastSyncedAtUtc" VARCHAR(64),
                        "IsActive" INTEGER NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS "ApiEndpointCitations" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "AppCode" VARCHAR(64) NOT NULL,
                        "HttpMethod" VARCHAR(16) NOT NULL,
                        "RouteTemplate" VARCHAR(256) NOT NULL,
                        "ControllerAction" VARCHAR(200) NOT NULL,
                        "DisplayName" VARCHAR(256) NOT NULL,
                        "FunctionCitation" TEXT NOT NULL,
                        "SourceReference" VARCHAR(256) NOT NULL,
                        "ParametersSchemaJson" TEXT NOT NULL,
                        "SamplePayloadJson" TEXT NOT NULL,
                        "RequiredRoles" VARCHAR(256) NOT NULL,
                        "RiskLevel" VARCHAR(32) NOT NULL,
                        "RequiresConfirmation" INTEGER NOT NULL,
                        "Enabled" INTEGER NOT NULL,
                        "UpdatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_ApiEndpoints_AppCode" ON "ApiEndpointCitations" ("AppCode");
                    CREATE TABLE IF NOT EXISTS "ChatbotRbacPolicies" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "SubjectType" VARCHAR(32) NOT NULL,
                        "SubjectKey" VARCHAR(160) NOT NULL,
                        "DisplayName" VARCHAR(200) NOT NULL,
                        "AppScope" TEXT NOT NULL,
                        "AllowedMethods" VARCHAR(128) NOT NULL,
                        "AllowedApiPatterns" TEXT NOT NULL,
                        "DeniedApiPatterns" TEXT NOT NULL,
                        "DailyQuota" INTEGER NOT NULL,
                        "RequireConfirmForWrites" INTEGER NOT NULL,
                        "IsSuspended" INTEGER NOT NULL,
                        "SuspendReason" TEXT,
                        "UpdatedBy" VARCHAR(128) NOT NULL,
                        "UpdatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_RbacPolicies_Subject" ON "ChatbotRbacPolicies" ("SubjectType", "SubjectKey");
                    CREATE TABLE IF NOT EXISTS "ManagedAccounts" (
                        "Email" VARCHAR(160) PRIMARY KEY,
                        "FullName" VARCHAR(200) NOT NULL,
                        "Roles" VARCHAR(256) NOT NULL,
                        "TenantId" VARCHAR(64) NOT NULL,
                        "Status" VARCHAR(32) NOT NULL,
                        "IsChatbotSuspended" INTEGER NOT NULL,
                        "SuspendReason" TEXT,
                        "RiskScore" INTEGER NOT NULL,
                        "LastActiveAtUtc" VARCHAR(64)
                    );
                    CREATE TABLE IF NOT EXISTS "RbacChangeHistory" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "ActorEmail" VARCHAR(160) NOT NULL,
                        "TargetSubject" VARCHAR(200) NOT NULL,
                        "ActionType" VARCHAR(64) NOT NULL,
                        "BeforeJson" TEXT NOT NULL,
                        "AfterJson" TEXT NOT NULL,
                        "Reason" TEXT NOT NULL,
                        "CreatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_RbacHistory_CreatedAt" ON "RbacChangeHistory" ("CreatedAtUtc");
                    CREATE TABLE IF NOT EXISTS "UserBehaviorEvents" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "UserEmail" VARCHAR(160) NOT NULL,
                        "UserRoles" VARCHAR(160) NOT NULL,
                        "TenantId" VARCHAR(64) NOT NULL,
                        "AppCode" VARCHAR(64) NOT NULL,
                        "PromptText" TEXT NOT NULL,
                        "TargetApi" VARCHAR(256) NOT NULL,
                        "HttpMethod" VARCHAR(16) NOT NULL,
                        "Outcome" VARCHAR(64) NOT NULL,
                        "RiskScore" INTEGER NOT NULL,
                        "AnomalyTag" VARCHAR(128),
                        "LatencyMs" INTEGER NOT NULL,
                        "IpAddress" VARCHAR(64),
                        "CreatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_BehaviorEvents_CreatedAt" ON "UserBehaviorEvents" ("CreatedAtUtc");
                    CREATE INDEX IF NOT EXISTS "IX_BehaviorEvents_User" ON "UserBehaviorEvents" ("UserEmail", "CreatedAtUtc");
                    CREATE TABLE IF NOT EXISTS "BehaviorAlerts" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "Severity" VARCHAR(32) NOT NULL,
                        "RuleCode" VARCHAR(64) NOT NULL,
                        "UserEmail" VARCHAR(160) NOT NULL,
                        "AppCode" VARCHAR(64) NOT NULL,
                        "Title" VARCHAR(256) NOT NULL,
                        "Detail" TEXT NOT NULL,
                        "Status" VARCHAR(32) NOT NULL,
                        "ResolvedBy" VARCHAR(160),
                        "ResolvedAtUtc" VARCHAR(64),
                        "CreatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_BehaviorAlerts_Status" ON "BehaviorAlerts" ("Status", "CreatedAtUtc");
                    CREATE TABLE IF NOT EXISTS "McpAccessTokens" (
                        "Id" VARCHAR(64) PRIMARY KEY,
                        "Name" VARCHAR(200) NOT NULL,
                        "RecipientEmail" VARCHAR(160) NOT NULL,
                        "TokenPrefix" VARCHAR(32) NOT NULL,
                        "TokenHashSha256" VARCHAR(128) NOT NULL UNIQUE,
                        "EncryptedToken" TEXT NOT NULL,
                        "AllowedApps" TEXT NOT NULL,
                        "AllowedMethods" VARCHAR(64) NOT NULL,
                        "AllowedRoles" VARCHAR(128) NOT NULL,
                        "MaxCalls" INTEGER NOT NULL,
                        "UsedCalls" INTEGER NOT NULL,
                        "ExpiresAtUtc" VARCHAR(64) NOT NULL,
                        "IsRevoked" INTEGER NOT NULL,
                        "RevokedReason" TEXT,
                        "LastUsedAtUtc" VARCHAR(64),
                        "CreatedBy" VARCHAR(160) NOT NULL,
                        "CreatedAtUtc" VARCHAR(64) NOT NULL
                    );
                    CREATE UNIQUE INDEX IF NOT EXISTS "IX_McpAccessTokens_Hash" ON "McpAccessTokens" ("TokenHashSha256");
                    """;
                await VinaSafeMigrator.ExecuteDdlAsync(conn, ddl, ct);

                if (await CountAsync(conn, "VaultKeys", ct) == 0)
                {
                    foreach (var k in CopilotHubSeedCatalog.BuildSeedVaultKeys(_crypto))
                    {
                        await InsertVaultKeyInternalAsync(conn, k, ct);
                    }
                }

                if (await CountAsync(conn, "RegisteredApps", ct) == 0)
                {
                    foreach (var app in CopilotHubSeedCatalog.Build39Apps())
                    {
                        await UpsertAppInternalAsync(conn, app, ct);
                    }
                }

                if (await CountAsync(conn, "ApiEndpointCitations", ct) == 0)
                {
                    foreach (var ep in CopilotHubSeedCatalog.BuildSeedEndpoints())
                    {
                        await InsertEndpointInternalAsync(conn, ep, ct);
                    }
                }

                if (await CountAsync(conn, "ChatbotRbacPolicies", ct) == 0)
                {
                    foreach (var pol in CopilotHubSeedCatalog.BuildSeedPolicies())
                    {
                        await InsertPolicyInternalAsync(conn, pol, ct);
                    }
                }

                if (await CountAsync(conn, "ManagedAccounts", ct) == 0)
                {
                    foreach (var acc in CopilotHubSeedCatalog.BuildSeedAccounts())
                    {
                        await UpsertAccountInternalAsync(conn, acc, ct);
                    }
                }

                if (await CountAsync(conn, "UserBehaviorEvents", ct) == 0)
                {
                    foreach (var ev in CopilotHubSeedCatalog.BuildSeedEvents())
                    {
                        await InsertBehaviorEventInternalAsync(conn, ev, ct);
                    }
                }

                if (await CountAsync(conn, "BehaviorAlerts", ct) == 0)
                {
                    foreach (var al in CopilotHubSeedCatalog.BuildSeedAlerts())
                    {
                        await InsertAlertInternalAsync(conn, al, ct);
                    }
                }

                if (await CountAsync(conn, "RbacChangeHistory", ct) == 0)
                {
                    foreach (var h in CopilotHubSeedCatalog.BuildSeedHistory())
                    {
                        await InsertHistoryInternalAsync(conn, h, ct);
                    }
                }

                if (await CountAsync(conn, "McpAccessTokens", ct) == 0)
                {
                    foreach (var tok in CopilotHubSeedCatalog.BuildSeedMcpTokens(_crypto))
                    {
                        await InsertMcpTokenInternalAsync(conn, tok, ct);
                    }
                }
            }, ct);
            _ready = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private static async Task<long> CountAsync(DbConnection conn, string table, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(table) || !System.Text.RegularExpressions.Regex.IsMatch(table, "^[A-Za-z0-9_]+$"))
            throw new ArgumentException("Invalid table identifier.", nameof(table));
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.Concat("SELECT COUNT(1) FROM \"", table, "\";");
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    // ==================== VAULT ====================

    public async Task<IReadOnlyList<VaultKeyDto>> ListVaultKeysAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var records = await _pool.ExecuteAsync(async conn =>
        {
            var list = new List<VaultKeyRecord>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","Name","KeyType","Provider","AppCode","EncryptedSecret","MaskedKey",
                       "EndpointUrl","ModelName","Priority","RateLimitPerMin","IsActive","Status",
                       "LastTestedAtUtc","LastTestStatus","RotatedAtUtc","UpdatedBy","UpdatedAtUtc"
                FROM "VaultKeys"
                ORDER BY "KeyType" ASC, "Priority" ASC, "Name" ASC;
                """;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadVaultKey(r));
            return list;
        }, ct);

        return records.Select(ToVaultDto).ToList();
    }

    public async Task<VaultKeyRecord?> GetVaultKeyRecordAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","Name","KeyType","Provider","AppCode","EncryptedSecret","MaskedKey",
                       "EndpointUrl","ModelName","Priority","RateLimitPerMin","IsActive","Status",
                       "LastTestedAtUtc","LastTestStatus","RotatedAtUtc","UpdatedBy","UpdatedAtUtc"
                FROM "VaultKeys" WHERE "Id" = @id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadVaultKey(r) : null;
        }, ct);
    }

    public async Task<VaultKeyDto> CreateVaultKeyAsync(CreateVaultKeyRequest req, string actorEmail, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var hasSecret = !string.IsNullOrWhiteSpace(req.RawSecret);
        var encrypted = hasSecret ? _crypto.Encrypt(req.RawSecret!.Trim()) : string.Empty;
        var masked = VaultCryptoService.MaskSecret(req.RawSecret);
        var record = new VaultKeyRecord(
            Id: $"vk-{Guid.NewGuid().ToString("N")[..10]}",
            Name: req.Name.Trim(),
            KeyType: string.IsNullOrWhiteSpace(req.KeyType) ? "AiProvider" : req.KeyType.Trim(),
            Provider: string.IsNullOrWhiteSpace(req.Provider) ? "Gemini" : req.Provider.Trim(),
            AppCode: string.IsNullOrWhiteSpace(req.AppCode) ? "Global" : req.AppCode.Trim(),
            EncryptedSecret: encrypted,
            MaskedKey: masked,
            EndpointUrl: req.EndpointUrl?.Trim(),
            ModelName: req.ModelName?.Trim(),
            Priority: Math.Clamp(req.Priority ?? 1, 1, 99),
            RateLimitPerMin: Math.Clamp(req.RateLimitPerMin ?? 60, 1, 10000),
            IsActive: req.IsActive ?? true,
            Status: hasSecret ? "Đã mã hóa AES-256-GCM" : "Chưa cấu hình khóa thật",
            LastTestedAtUtc: null,
            LastTestStatus: hasSecret ? "Chưa kiểm tra" : "Chưa cấu hình khóa thật",
            RotatedAtUtc: hasSecret ? now : null,
            UpdatedBy: actorEmail,
            UpdatedAtUtc: now);

        await _pool.ExecuteAsync(conn => InsertVaultKeyInternalAsync(conn, record, ct), ct);
        return ToVaultDto(record);
    }

    public async Task<VaultKeyDto?> UpdateVaultKeyAsync(string id, UpdateVaultKeyRequest req, string actorEmail, CancellationToken ct = default)
    {
        var cur = await GetVaultKeyRecordAsync(id, ct);
        if (cur is null) return null;

        var now = DateTimeOffset.UtcNow;
        var rotating = !string.IsNullOrWhiteSpace(req.RawSecret);
        var next = cur with
        {
            Name = string.IsNullOrWhiteSpace(req.Name) ? cur.Name : req.Name.Trim(),
            KeyType = string.IsNullOrWhiteSpace(req.KeyType) ? cur.KeyType : req.KeyType.Trim(),
            Provider = string.IsNullOrWhiteSpace(req.Provider) ? cur.Provider : req.Provider.Trim(),
            AppCode = string.IsNullOrWhiteSpace(req.AppCode) ? cur.AppCode : req.AppCode.Trim(),
            EncryptedSecret = rotating ? _crypto.Encrypt(req.RawSecret!.Trim()) : cur.EncryptedSecret,
            MaskedKey = rotating ? VaultCryptoService.MaskSecret(req.RawSecret) : cur.MaskedKey,
            EndpointUrl = req.EndpointUrl is null ? cur.EndpointUrl : req.EndpointUrl.Trim(),
            ModelName = req.ModelName is null ? cur.ModelName : req.ModelName.Trim(),
            Priority = req.Priority.HasValue ? Math.Clamp(req.Priority.Value, 1, 99) : cur.Priority,
            RateLimitPerMin = req.RateLimitPerMin.HasValue ? Math.Clamp(req.RateLimitPerMin.Value, 1, 10000) : cur.RateLimitPerMin,
            IsActive = req.IsActive ?? cur.IsActive,
            Status = rotating ? "Đã xoay khóa AES-256-GCM" : cur.Status,
            RotatedAtUtc = rotating ? now : cur.RotatedAtUtc,
            UpdatedBy = actorEmail,
            UpdatedAtUtc = now
        };

        await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "VaultKeys"
                SET "Name"=@name,"KeyType"=@kt,"Provider"=@prov,"AppCode"=@app,
                    "EncryptedSecret"=@enc,"MaskedKey"=@mask,"EndpointUrl"=@url,"ModelName"=@model,
                    "Priority"=@prio,"RateLimitPerMin"=@rl,"IsActive"=@act,"Status"=@st,
                    "RotatedAtUtc"=@rot,"UpdatedBy"=@uby,"UpdatedAtUtc"=@uat
                WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", next.Id);
            VinaDbUtil.AddParameter(cmd, "@name", next.Name);
            VinaDbUtil.AddParameter(cmd, "@kt", next.KeyType);
            VinaDbUtil.AddParameter(cmd, "@prov", next.Provider);
            VinaDbUtil.AddParameter(cmd, "@app", next.AppCode);
            VinaDbUtil.AddParameter(cmd, "@enc", next.EncryptedSecret);
            VinaDbUtil.AddParameter(cmd, "@mask", next.MaskedKey);
            VinaDbUtil.AddParameter(cmd, "@url", next.EndpointUrl);
            VinaDbUtil.AddParameter(cmd, "@model", next.ModelName);
            VinaDbUtil.AddParameter(cmd, "@prio", next.Priority);
            VinaDbUtil.AddParameter(cmd, "@rl", next.RateLimitPerMin);
            VinaDbUtil.AddParameter(cmd, "@act", next.IsActive ? 1 : 0);
            VinaDbUtil.AddParameter(cmd, "@st", next.Status);
            VinaDbUtil.AddParameter(cmd, "@rot", next.RotatedAtUtc?.ToString("O"));
            VinaDbUtil.AddParameter(cmd, "@uby", next.UpdatedBy);
            VinaDbUtil.AddParameter(cmd, "@uat", next.UpdatedAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }, ct);

        return ToVaultDto(next);
    }

    public async Task<VaultKeyDto?> ToggleVaultKeyAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        var cur = await GetVaultKeyRecordAsync(id, ct);
        if (cur is null) return null;
        return await UpdateVaultKeyAsync(id, new UpdateVaultKeyRequest(null, null, null, null, null, null, null, null, null, !cur.IsActive), actorEmail, ct);
    }

    public async Task RecordVaultKeyTestAsync(string id, string status, DateTimeOffset testedAt, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "VaultKeys"
                SET "LastTestedAtUtc"=@ts, "LastTestStatus"=@st, "UpdatedAtUtc"=@ts
                WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            VinaDbUtil.AddParameter(cmd, "@ts", testedAt.ToString("O"));
            VinaDbUtil.AddParameter(cmd, "@st", status);
            await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    public async Task<bool> DeleteVaultKeyAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM \"VaultKeys\" WHERE \"Id\"=@id;";
            VinaDbUtil.AddParameter(cmd, "@id", id);
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }, ct);
    }

    public static VaultKeyDto ToVaultDto(VaultKeyRecord r) => new(
        Id: r.Id,
        Name: r.Name,
        KeyType: r.KeyType,
        Provider: r.Provider,
        AppCode: r.AppCode,
        MaskedKey: r.MaskedKey,
        EndpointUrl: r.EndpointUrl,
        ModelName: r.ModelName,
        Priority: r.Priority,
        RateLimitPerMin: r.RateLimitPerMin,
        IsActive: r.IsActive,
        Status: r.Status,
        LastTestedAtUtc: r.LastTestedAtUtc,
        LastTestStatus: r.LastTestStatus,
        RotatedAtUtc: r.RotatedAtUtc,
        UpdatedBy: r.UpdatedBy,
        UpdatedAtUtc: r.UpdatedAtUtc);

    // ==================== REGISTRY (APPS & ENDPOINTS) ====================

    public async Task<IReadOnlyList<RegisteredAppDto>> ListAppsAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            await using (var cCmd = conn.CreateCommand())
            {
                cCmd.CommandText = "SELECT \"AppCode\", COUNT(1) FROM \"ApiEndpointCitations\" GROUP BY \"AppCode\";";
                await using var cr = await cCmd.ExecuteReaderAsync(ct);
                while (await cr.ReadAsync(ct))
                {
                    counts[cr.GetString(0)] = Convert.ToInt32(cr.GetValue(1));
                }
            }

            var list = new List<RegisteredAppDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "AppCode","AppName","Category","BaseUrl","SyncStatus","LastSyncedAtUtc","IsActive"
                FROM "RegisteredApps"
                ORDER BY "Category" ASC, "AppCode" ASC;
                """;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var code = r.GetString(0);
                list.Add(new RegisteredAppDto(
                    AppCode: code,
                    AppName: r.GetString(1),
                    Category: r.GetString(2),
                    BaseUrl: r.GetString(3),
                    SyncStatus: r.GetString(4),
                    EndpointCount: counts.GetValueOrDefault(code, 0),
                    LastSyncedAtUtc: ParseNullableDto(r, 5),
                    IsActive: Convert.ToInt32(r.GetValue(6)) == 1));
            }
            return list;
        }, ct);
    }

    public async Task<RegisteredAppDto?> GetAppAsync(string appCode, CancellationToken ct = default)
    {
        var apps = await ListAppsAsync(ct);
        return apps.FirstOrDefault(a => a.AppCode.Equals(appCode, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<RegisteredAppDto> UpsertAppAsync(UpsertAppRequest req, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var dto = new RegisteredAppDto(
            AppCode: req.AppCode.Trim(),
            AppName: string.IsNullOrWhiteSpace(req.AppName) ? req.AppCode.Trim() : req.AppName.Trim(),
            Category: string.IsNullOrWhiteSpace(req.Category) ? "Ứng dụng VinaCore" : req.Category.Trim(),
            BaseUrl: req.BaseUrl.Trim().TrimEnd('/'),
            SyncStatus: "Configured",
            EndpointCount: 0,
            LastSyncedAtUtc: now,
            IsActive: req.IsActive ?? true);

        await _pool.ExecuteAsync(conn => UpsertAppInternalAsync(conn, dto, ct), ct);
        return (await GetAppAsync(dto.AppCode, ct)) ?? dto;
    }

    public async Task UpdateAppSyncStatusAsync(string appCode, string status, DateTimeOffset syncedAt, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "RegisteredApps"
                SET "SyncStatus"=@st, "LastSyncedAtUtc"=@ts
                WHERE lower("AppCode") = lower(@code);
                """;
            VinaDbUtil.AddParameter(cmd, "@code", appCode);
            VinaDbUtil.AddParameter(cmd, "@st", status);
            VinaDbUtil.AddParameter(cmd, "@ts", syncedAt.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    public async Task<IReadOnlyList<ApiEndpointCitationDto>> ListEndpointsAsync(
        string? appCode = null,
        string? method = null,
        string? risk = null,
        string? q = null,
        CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            var where = new List<string> { "1 = 1" };
            var prms = new List<(string, object?)>();

            if (!string.IsNullOrWhiteSpace(appCode) && !appCode.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("lower(\"AppCode\") = lower(@app)");
                prms.Add(("@app", appCode.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(method) && !method.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("upper(\"HttpMethod\") = upper(@m)");
                prms.Add(("@m", method.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(risk) && !risk.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("lower(\"RiskLevel\") = lower(@rk)");
                prms.Add(("@rk", risk.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(lower(\"DisplayName\") LIKE @q OR lower(\"FunctionCitation\") LIKE @q OR lower(\"RouteTemplate\") LIKE @q OR lower(\"AppCode\") LIKE @q OR lower(\"ControllerAction\") LIKE @q)");
                prms.Add(("@q", $"%{q.Trim().ToLowerInvariant()}%"));
            }

            var list = new List<ApiEndpointCitationDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = string.Concat(
                "SELECT \"Id\",\"AppCode\",\"HttpMethod\",\"RouteTemplate\",\"ControllerAction\",\"DisplayName\",",
                "\"FunctionCitation\",\"SourceReference\",\"ParametersSchemaJson\",\"SamplePayloadJson\",",
                "\"RequiredRoles\",\"RiskLevel\",\"RequiresConfirmation\",\"Enabled\",\"UpdatedAtUtc\" ",
                "FROM \"ApiEndpointCitations\" ",
                "WHERE ", string.Join(" AND ", where), " ",
                "ORDER BY \"AppCode\" ASC, \"RouteTemplate\" ASC, \"HttpMethod\" ASC;");
            foreach (var (n, v) in prms) VinaDbUtil.AddParameter(cmd, n, v);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadEndpoint(r));
            return list;
        }, ct);
    }

    public async Task<ApiEndpointCitationDto?> GetEndpointByIdAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","AppCode","HttpMethod","RouteTemplate","ControllerAction","DisplayName",
                       "FunctionCitation","SourceReference","ParametersSchemaJson","SamplePayloadJson",
                       "RequiredRoles","RiskLevel","RequiresConfirmation","Enabled","UpdatedAtUtc"
                FROM "ApiEndpointCitations" WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadEndpoint(r) : null;
        }, ct);
    }

    public async Task<ApiEndpointCitationDto?> FindEndpointByRouteAsync(string appCode, string httpMethod, string routeTemplate, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","AppCode","HttpMethod","RouteTemplate","ControllerAction","DisplayName",
                       "FunctionCitation","SourceReference","ParametersSchemaJson","SamplePayloadJson",
                       "RequiredRoles","RiskLevel","RequiresConfirmation","Enabled","UpdatedAtUtc"
                FROM "ApiEndpointCitations"
                WHERE lower("AppCode") = lower(@app) AND upper("HttpMethod") = upper(@m) AND lower("RouteTemplate") = lower(@rt)
                LIMIT 1;
                """;
            VinaDbUtil.AddParameter(cmd, "@app", appCode);
            VinaDbUtil.AddParameter(cmd, "@m", httpMethod);
            VinaDbUtil.AddParameter(cmd, "@rt", routeTemplate);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadEndpoint(r) : null;
        }, ct);
    }

    public async Task<ApiEndpointCitationDto> UpsertEndpointAsync(UpsertApiEndpointRequest req, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var existing = await FindEndpointByRouteAsync(req.AppCode.Trim(), req.HttpMethod.Trim(), req.RouteTemplate.Trim(), ct);
        if (existing is not null)
        {
            return (await UpdateEndpointAsync(existing.Id, req, ct))!;
        }

        var method = req.HttpMethod.Trim().ToUpperInvariant();
        var isWrite = method is "POST" or "PUT" or "PATCH" or "DELETE";
        var dto = new ApiEndpointCitationDto(
            Id: $"ep-{Guid.NewGuid().ToString("N")[..10]}",
            AppCode: req.AppCode.Trim(),
            HttpMethod: method,
            RouteTemplate: req.RouteTemplate.Trim(),
            ControllerAction: string.IsNullOrWhiteSpace(req.ControllerAction) ? $"{req.AppCode.Trim()}.Endpoint" : req.ControllerAction.Trim(),
            DisplayName: req.DisplayName.Trim(),
            FunctionCitation: req.FunctionCitation.Trim(),
            SourceReference: string.IsNullOrWhiteSpace(req.SourceReference) ? $"{req.AppCode.Trim()}:{req.RouteTemplate.Trim()}" : req.SourceReference.Trim(),
            ParametersSchemaJson: string.IsNullOrWhiteSpace(req.ParametersSchemaJson) ? "{}" : req.ParametersSchemaJson.Trim(),
            SamplePayloadJson: string.IsNullOrWhiteSpace(req.SamplePayloadJson) ? "{}" : req.SamplePayloadJson.Trim(),
            RequiredRoles: string.IsNullOrWhiteSpace(req.RequiredRoles) ? (isWrite ? "Manager,Admin,SuperAdmin" : "Staff,Manager,Admin,SuperAdmin") : req.RequiredRoles.Trim(),
            RiskLevel: string.IsNullOrWhiteSpace(req.RiskLevel) ? (isWrite ? "Medium" : "Low") : req.RiskLevel.Trim(),
            RequiresConfirmation: req.RequiresConfirmation ?? isWrite,
            Enabled: req.Enabled ?? true,
            UpdatedAtUtc: DateTimeOffset.UtcNow);

        await _pool.ExecuteAsync(conn => InsertEndpointInternalAsync(conn, dto, ct), ct);
        return dto;
    }

    public async Task<ApiEndpointCitationDto?> UpdateEndpointAsync(string id, UpsertApiEndpointRequest req, CancellationToken ct = default)
    {
        var cur = await GetEndpointByIdAsync(id, ct);
        if (cur is null) return null;

        var next = cur with
        {
            AppCode = string.IsNullOrWhiteSpace(req.AppCode) ? cur.AppCode : req.AppCode.Trim(),
            HttpMethod = string.IsNullOrWhiteSpace(req.HttpMethod) ? cur.HttpMethod : req.HttpMethod.Trim().ToUpperInvariant(),
            RouteTemplate = string.IsNullOrWhiteSpace(req.RouteTemplate) ? cur.RouteTemplate : req.RouteTemplate.Trim(),
            ControllerAction = string.IsNullOrWhiteSpace(req.ControllerAction) ? cur.ControllerAction : req.ControllerAction.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? cur.DisplayName : req.DisplayName.Trim(),
            FunctionCitation = string.IsNullOrWhiteSpace(req.FunctionCitation) ? cur.FunctionCitation : req.FunctionCitation.Trim(),
            SourceReference = string.IsNullOrWhiteSpace(req.SourceReference) ? cur.SourceReference : req.SourceReference.Trim(),
            ParametersSchemaJson = string.IsNullOrWhiteSpace(req.ParametersSchemaJson) ? cur.ParametersSchemaJson : req.ParametersSchemaJson.Trim(),
            SamplePayloadJson = string.IsNullOrWhiteSpace(req.SamplePayloadJson) ? cur.SamplePayloadJson : req.SamplePayloadJson.Trim(),
            RequiredRoles = string.IsNullOrWhiteSpace(req.RequiredRoles) ? cur.RequiredRoles : req.RequiredRoles.Trim(),
            RiskLevel = string.IsNullOrWhiteSpace(req.RiskLevel) ? cur.RiskLevel : req.RiskLevel.Trim(),
            RequiresConfirmation = req.RequiresConfirmation ?? cur.RequiresConfirmation,
            Enabled = req.Enabled ?? cur.Enabled,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

        await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "ApiEndpointCitations"
                SET "AppCode"=@app,"HttpMethod"=@m,"RouteTemplate"=@rt,"ControllerAction"=@ca,
                    "DisplayName"=@dn,"FunctionCitation"=@fc,"SourceReference"=@sr,
                    "ParametersSchemaJson"=@ps,"SamplePayloadJson"=@sp,"RequiredRoles"=@rr,
                    "RiskLevel"=@rk,"RequiresConfirmation"=@rc,"Enabled"=@en,"UpdatedAtUtc"=@uat
                WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", next.Id);
            VinaDbUtil.AddParameter(cmd, "@app", next.AppCode);
            VinaDbUtil.AddParameter(cmd, "@m", next.HttpMethod);
            VinaDbUtil.AddParameter(cmd, "@rt", next.RouteTemplate);
            VinaDbUtil.AddParameter(cmd, "@ca", next.ControllerAction);
            VinaDbUtil.AddParameter(cmd, "@dn", next.DisplayName);
            VinaDbUtil.AddParameter(cmd, "@fc", next.FunctionCitation);
            VinaDbUtil.AddParameter(cmd, "@sr", next.SourceReference);
            VinaDbUtil.AddParameter(cmd, "@ps", next.ParametersSchemaJson);
            VinaDbUtil.AddParameter(cmd, "@sp", next.SamplePayloadJson);
            VinaDbUtil.AddParameter(cmd, "@rr", next.RequiredRoles);
            VinaDbUtil.AddParameter(cmd, "@rk", next.RiskLevel);
            VinaDbUtil.AddParameter(cmd, "@rc", next.RequiresConfirmation ? 1 : 0);
            VinaDbUtil.AddParameter(cmd, "@en", next.Enabled ? 1 : 0);
            VinaDbUtil.AddParameter(cmd, "@uat", next.UpdatedAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }, ct);

        return next;
    }

    public async Task<bool> DeleteEndpointAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM \"ApiEndpointCitations\" WHERE \"Id\"=@id;";
            VinaDbUtil.AddParameter(cmd, "@id", id);
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }, ct);
    }

    // ==================== RBAC POLICIES & ACCOUNTS & HISTORY ====================

    public async Task<IReadOnlyList<ChatbotRbacPolicyDto>> ListPoliciesAsync(string? q = null, string? subjectType = null, string? appCode = null, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var list = await _pool.ExecuteAsync(async conn =>
        {
            var where = new List<string> { "1 = 1" };
            var prms = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(subjectType) && !subjectType.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("lower(\"SubjectType\") = lower(@st)");
                prms.Add(("@st", subjectType.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(lower(\"SubjectKey\") LIKE @q OR lower(\"DisplayName\") LIKE @q OR lower(\"AppScope\") LIKE @q OR lower(\"AllowedApiPatterns\") LIKE @q)");
                prms.Add(("@q", $"%{q.Trim().ToLowerInvariant()}%"));
            }

            var items = new List<ChatbotRbacPolicyDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = string.Concat(
                "SELECT \"Id\",\"SubjectType\",\"SubjectKey\",\"DisplayName\",\"AppScope\",\"AllowedMethods\",",
                "\"AllowedApiPatterns\",\"DeniedApiPatterns\",\"DailyQuota\",\"RequireConfirmForWrites\",",
                "\"IsSuspended\",\"SuspendReason\",\"UpdatedBy\",\"UpdatedAtUtc\" ",
                "FROM \"ChatbotRbacPolicies\" ",
                "WHERE ", string.Join(" AND ", where), " ",
                "ORDER BY \"SubjectType\" ASC, \"SubjectKey\" ASC;");
            foreach (var (n, v) in prms) VinaDbUtil.AddParameter(cmd, n, v);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) items.Add(ReadPolicy(r));
            return items;
        }, ct);

        if (!string.IsNullOrWhiteSpace(appCode) && !appCode.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            var target = appCode.Trim();
            list = list.Where(p => MatchesAppScope(p.AppScope, target)).ToList();
        }

        return list;
    }

    private static bool MatchesAppScope(string? appScope, string targetAppCode)
    {
        var raw = (appScope ?? "*").Trim();
        if (string.IsNullOrEmpty(raw) || raw == "*") return true;
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(item => item == "*" || item.Equals(targetAppCode, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ChatbotRbacPolicyDto?> GetPolicyByIdAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","SubjectType","SubjectKey","DisplayName","AppScope","AllowedMethods",
                       "AllowedApiPatterns","DeniedApiPatterns","DailyQuota","RequireConfirmForWrites",
                       "IsSuspended","SuspendReason","UpdatedBy","UpdatedAtUtc"
                FROM "ChatbotRbacPolicies" WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadPolicy(r) : null;
        }, ct);
    }

    public Task<ChatbotRbacPolicyDto?> FindPolicyBySubjectAsync(string subjectType, string subjectKey, CancellationToken ct = default)
        => FindPolicyBySubjectAsync(subjectType, subjectKey, appScope: null, ct);

    public async Task<ChatbotRbacPolicyDto?> FindPolicyBySubjectAsync(string subjectType, string subjectKey, string? appScope, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            if (appScope is not null)
            {
                cmd.CommandText = """
                    SELECT "Id","SubjectType","SubjectKey","DisplayName","AppScope","AllowedMethods",
                           "AllowedApiPatterns","DeniedApiPatterns","DailyQuota","RequireConfirmForWrites",
                           "IsSuspended","SuspendReason","UpdatedBy","UpdatedAtUtc"
                    FROM "ChatbotRbacPolicies"
                    WHERE lower("SubjectType") = lower(@st)
                      AND lower("SubjectKey") = lower(@sk)
                      AND lower("AppScope") = lower(@scope)
                    LIMIT 1;
                    """;
                VinaDbUtil.AddParameter(cmd, "@scope", appScope);
            }
            else
            {
                cmd.CommandText = """
                    SELECT "Id","SubjectType","SubjectKey","DisplayName","AppScope","AllowedMethods",
                           "AllowedApiPatterns","DeniedApiPatterns","DailyQuota","RequireConfirmForWrites",
                           "IsSuspended","SuspendReason","UpdatedBy","UpdatedAtUtc"
                    FROM "ChatbotRbacPolicies"
                    WHERE lower("SubjectType") = lower(@st) AND lower("SubjectKey") = lower(@sk)
                    LIMIT 1;
                    """;
            }
            VinaDbUtil.AddParameter(cmd, "@st", subjectType);
            VinaDbUtil.AddParameter(cmd, "@sk", subjectKey);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadPolicy(r) : null;
        }, ct);
    }

    public async Task<ChatbotRbacPolicyDto> UpsertPolicyAsync(UpsertRbacPolicyRequest req, string actorEmail, string reason = "Cập nhật chính sách RBAC", CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var normalizedSubjectType = string.IsNullOrWhiteSpace(req.SubjectType) ? "Role" : req.SubjectType.Trim();
        var normalizedSubjectKey = req.SubjectKey.Trim();
        var normalizedAppScope = string.IsNullOrWhiteSpace(req.AppScope) ? "*" : req.AppScope.Trim();
        var existing = await FindPolicyBySubjectAsync(normalizedSubjectType, normalizedSubjectKey, normalizedAppScope, ct);
        if (existing is not null)
        {
            return (await UpdatePolicyAsync(existing.Id, req, actorEmail, reason, ct))!;
        }

        var now = DateTimeOffset.UtcNow;
        var pol = new ChatbotRbacPolicyDto(
            Id: $"pol-{Guid.NewGuid().ToString("N")[..10]}",
            SubjectType: normalizedSubjectType,
            SubjectKey: normalizedSubjectKey,
            DisplayName: string.IsNullOrWhiteSpace(req.DisplayName) ? $"{normalizedSubjectType}:{normalizedSubjectKey}" : req.DisplayName.Trim(),
            AppScope: normalizedAppScope,
            AllowedMethods: string.IsNullOrWhiteSpace(req.AllowedMethods) ? "GET" : req.AllowedMethods.Trim().ToUpperInvariant(),
            AllowedApiPatterns: req.AllowedApiPatterns is null
                ? (string.IsNullOrWhiteSpace(req.DeniedApiPatterns) ? "/api/v1/*" : string.Empty)
                : req.AllowedApiPatterns.Trim(),
            DeniedApiPatterns: req.DeniedApiPatterns?.Trim() ?? string.Empty,
            DailyQuota: Math.Clamp(req.DailyQuota ?? 200, 1, 50000),
            RequireConfirmForWrites: req.RequireConfirmForWrites ?? true,
            IsSuspended: req.IsSuspended ?? false,
            SuspendReason: req.SuspendReason?.Trim(),
            UpdatedBy: actorEmail,
            UpdatedAtUtc: now);

        await _pool.ExecuteAsync(async conn =>
        {
            await InsertPolicyInternalAsync(conn, pol, ct);
            await InsertHistoryInternalAsync(conn, new RbacChangeHistoryDto(
                Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
                ActorEmail: actorEmail,
                TargetSubject: $"{pol.SubjectType}:{pol.SubjectKey}",
                ActionType: "CREATE_POLICY",
                BeforeJson: "{}",
                AfterJson: JsonSerializer.Serialize(pol),
                Reason: reason,
                CreatedAtUtc: now), ct);
        }, ct);

        return pol;
    }

    public async Task<ChatbotRbacPolicyDto?> UpdatePolicyAsync(string id, UpsertRbacPolicyRequest req, string actorEmail, string reason = "Cập nhật chính sách RBAC", CancellationToken ct = default)
    {
        var cur = await GetPolicyByIdAsync(id, ct);
        if (cur is null) return null;

        var now = DateTimeOffset.UtcNow;
        var next = cur with
        {
            SubjectType = string.IsNullOrWhiteSpace(req.SubjectType) ? cur.SubjectType : req.SubjectType.Trim(),
            SubjectKey = string.IsNullOrWhiteSpace(req.SubjectKey) ? cur.SubjectKey : req.SubjectKey.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? cur.DisplayName : req.DisplayName.Trim(),
            AppScope = req.AppScope is null ? cur.AppScope : req.AppScope.Trim(),
            AllowedMethods = req.AllowedMethods is null ? cur.AllowedMethods : req.AllowedMethods.Trim().ToUpperInvariant(),
            AllowedApiPatterns = req.AllowedApiPatterns is null ? cur.AllowedApiPatterns : req.AllowedApiPatterns.Trim(),
            DeniedApiPatterns = req.DeniedApiPatterns is null ? cur.DeniedApiPatterns : req.DeniedApiPatterns.Trim(),
            DailyQuota = req.DailyQuota.HasValue ? Math.Clamp(req.DailyQuota.Value, 1, 50000) : cur.DailyQuota,
            RequireConfirmForWrites = req.RequireConfirmForWrites ?? cur.RequireConfirmForWrites,
            IsSuspended = req.IsSuspended ?? cur.IsSuspended,
            SuspendReason = req.SuspendReason is null ? cur.SuspendReason : req.SuspendReason.Trim(),
            UpdatedBy = actorEmail,
            UpdatedAtUtc = now
        };

        await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "ChatbotRbacPolicies"
                SET "SubjectType"=@st,"SubjectKey"=@sk,"DisplayName"=@dn,"AppScope"=@as,
                    "AllowedMethods"=@am,"AllowedApiPatterns"=@ap,"DeniedApiPatterns"=@dp,
                    "DailyQuota"=@dq,"RequireConfirmForWrites"=@rcw,"IsSuspended"=@susp,
                    "SuspendReason"=@sr,"UpdatedBy"=@uby,"UpdatedAtUtc"=@uat
                WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", next.Id);
            VinaDbUtil.AddParameter(cmd, "@st", next.SubjectType);
            VinaDbUtil.AddParameter(cmd, "@sk", next.SubjectKey);
            VinaDbUtil.AddParameter(cmd, "@dn", next.DisplayName);
            VinaDbUtil.AddParameter(cmd, "@as", next.AppScope);
            VinaDbUtil.AddParameter(cmd, "@am", next.AllowedMethods);
            VinaDbUtil.AddParameter(cmd, "@ap", next.AllowedApiPatterns);
            VinaDbUtil.AddParameter(cmd, "@dp", next.DeniedApiPatterns);
            VinaDbUtil.AddParameter(cmd, "@dq", next.DailyQuota);
            VinaDbUtil.AddParameter(cmd, "@rcw", next.RequireConfirmForWrites ? 1 : 0);
            VinaDbUtil.AddParameter(cmd, "@susp", next.IsSuspended ? 1 : 0);
            VinaDbUtil.AddParameter(cmd, "@sr", next.SuspendReason);
            VinaDbUtil.AddParameter(cmd, "@uby", next.UpdatedBy);
            VinaDbUtil.AddParameter(cmd, "@uat", next.UpdatedAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);

            await InsertHistoryInternalAsync(conn, new RbacChangeHistoryDto(
                Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
                ActorEmail: actorEmail,
                TargetSubject: $"{next.SubjectType}:{next.SubjectKey}",
                ActionType: "UPDATE_POLICY",
                BeforeJson: JsonSerializer.Serialize(cur),
                AfterJson: JsonSerializer.Serialize(next),
                Reason: reason,
                CreatedAtUtc: now), ct);
        }, ct);

        return next;
    }

    public async Task<bool> DeletePolicyAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        var cur = await GetPolicyByIdAsync(id, ct);
        if (cur is null) return false;

        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM \"ChatbotRbacPolicies\" WHERE \"Id\"=@id;";
            VinaDbUtil.AddParameter(cmd, "@id", id);
            var ok = await cmd.ExecuteNonQueryAsync(ct) > 0;
            if (ok)
            {
                await InsertHistoryInternalAsync(conn, new RbacChangeHistoryDto(
                    Id: $"rh-{Guid.NewGuid().ToString("N")[..10]}",
                    ActorEmail: actorEmail,
                    TargetSubject: $"{cur.SubjectType}:{cur.SubjectKey}",
                    ActionType: "DELETE_POLICY",
                    BeforeJson: JsonSerializer.Serialize(cur),
                    AfterJson: "{}",
                    Reason: "Xóa chính sách RBAC",
                    CreatedAtUtc: DateTimeOffset.UtcNow), ct);
            }
            return ok;
        }, ct);
    }

    public async Task<IReadOnlyList<ManagedAccountDto>> ListAccountsAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var since = DateTimeOffset.UtcNow.AddHours(-24).ToString("O");

        return await _pool.ExecuteAsync(async conn =>
        {
            var stats = new Dictionary<string, (int Calls, int Denied, int MaxRisk)>(StringComparer.OrdinalIgnoreCase);
            await using (var sCmd = conn.CreateCommand())
            {
                sCmd.CommandText = """
                    SELECT lower("UserEmail"),
                           COUNT(1),
                           SUM(CASE WHEN "Outcome" IN ('BlockedByRbac','BlockedSecurityGuard') THEN 1 ELSE 0 END),
                           MAX("RiskScore")
                    FROM "UserBehaviorEvents"
                    WHERE "CreatedAtUtc" >= @since
                    GROUP BY lower("UserEmail");
                    """;
                VinaDbUtil.AddParameter(sCmd, "@since", since);
                await using var sr = await sCmd.ExecuteReaderAsync(ct);
                while (await sr.ReadAsync(ct))
                {
                    stats[sr.GetString(0)] = (
                        Convert.ToInt32(sr.GetValue(1)),
                        sr.IsDBNull(2) ? 0 : Convert.ToInt32(sr.GetValue(2)),
                        sr.IsDBNull(3) ? 0 : Convert.ToInt32(sr.GetValue(3)));
                }
            }

            var list = new List<ManagedAccountDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Email","FullName","Roles","TenantId","Status","IsChatbotSuspended",
                       "SuspendReason","RiskScore","LastActiveAtUtc"
                FROM "ManagedAccounts"
                ORDER BY "IsChatbotSuspended" DESC, "RiskScore" DESC, "Email" ASC;
                """;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var email = r.GetString(0);
                var st = stats.GetValueOrDefault(email.ToLowerInvariant());
                var storedRisk = Convert.ToInt32(r.GetValue(7));
                list.Add(new ManagedAccountDto(
                    Email: email,
                    FullName: r.GetString(1),
                    Roles: r.GetString(2),
                    TenantId: r.GetString(3),
                    Status: r.GetString(4),
                    IsChatbotSuspended: Convert.ToInt32(r.GetValue(5)) == 1,
                    SuspendReason: r.IsDBNull(6) ? null : r.GetString(6),
                    RiskScore: Math.Max(storedRisk, st.MaxRisk),
                    Calls24h: st.Calls,
                    Denied24h: st.Denied,
                    LastActiveAtUtc: ParseNullableDto(r, 8)));
            }
            return list;
        }, ct);
    }

    public async Task<ManagedAccountDto?> GetAccountAsync(string email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var accounts = await ListAccountsAsync(ct);
        return accounts.FirstOrDefault(a => a.Email.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public async Task<ManagedAccountDto> UpsertAccountAsync(ManagedAccountDto account, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(conn => UpsertAccountInternalAsync(conn, account, ct), ct);
        return (await GetAccountAsync(account.Email, ct)) ?? account;
    }

    public async Task AddRbacHistoryAsync(RbacChangeHistoryDto entry, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(conn => InsertHistoryInternalAsync(conn, entry, ct), ct);
    }

    public async Task<IReadOnlyList<RbacChangeHistoryDto>> ListRbacHistoryAsync(int limit = 100, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var safeLimit = Math.Clamp(limit, 1, 500);
        return await _pool.ExecuteAsync(async conn =>
        {
            var list = new List<RbacChangeHistoryDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","ActorEmail","TargetSubject","ActionType","BeforeJson","AfterJson","Reason","CreatedAtUtc"
                FROM "RbacChangeHistory"
                ORDER BY "CreatedAtUtc" DESC
                LIMIT @lim;
                """;
            VinaDbUtil.AddParameter(cmd, "@lim", safeLimit);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                list.Add(new RbacChangeHistoryDto(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetString(4), r.GetString(5), r.GetString(6), ParseDto(r.GetString(7))));
            }
            return list;
        }, ct);
    }

    // ==================== BEHAVIOR EVENTS & ALERTS ====================

    public async Task AddBehaviorEventAsync(UserBehaviorEventDto ev, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(conn => InsertBehaviorEventInternalAsync(conn, ev, ct), ct);
    }

    public async Task<IReadOnlyList<UserBehaviorEventDto>> ListBehaviorEventsAsync(
        string? userEmail = null,
        string? appCode = null,
        string? outcome = null,
        int? minRisk = null,
        int limit = 100,
        CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var safeLimit = Math.Clamp(limit, 1, 500);
        return await _pool.ExecuteAsync(async conn =>
        {
            var where = new List<string> { "1 = 1" };
            var prms = new List<(string, object?)>();

            if (!string.IsNullOrWhiteSpace(userEmail))
            {
                where.Add("lower(\"UserEmail\") LIKE @ue");
                prms.Add(("@ue", $"%{userEmail.Trim().ToLowerInvariant()}%"));
            }
            if (!string.IsNullOrWhiteSpace(appCode) && !appCode.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("lower(\"AppCode\") = lower(@app)");
                prms.Add(("@app", appCode.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(outcome) && !outcome.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("lower(\"Outcome\") = lower(@out)");
                prms.Add(("@out", outcome.Trim()));
            }
            if (minRisk.HasValue && minRisk.Value > 0)
            {
                where.Add("\"RiskScore\" >= @mr");
                prms.Add(("@mr", minRisk.Value));
            }

            var list = new List<UserBehaviorEventDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = string.Concat(
                "SELECT \"Id\",\"UserEmail\",\"UserRoles\",\"TenantId\",\"AppCode\",\"PromptText\",\"TargetApi\",",
                "\"HttpMethod\",\"Outcome\",\"RiskScore\",\"AnomalyTag\",\"LatencyMs\",\"IpAddress\",\"CreatedAtUtc\" ",
                "FROM \"UserBehaviorEvents\" ",
                "WHERE ", string.Join(" AND ", where), " ",
                "ORDER BY \"CreatedAtUtc\" DESC ",
                "LIMIT @lim;");
            foreach (var (n, v) in prms) VinaDbUtil.AddParameter(cmd, n, v);
            VinaDbUtil.AddParameter(cmd, "@lim", safeLimit);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadBehaviorEvent(r));
            return list;
        }, ct);
    }

    public async Task<int> CountRecentBlockedByRbacAsync(string userEmail, TimeSpan window, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var since = DateTimeOffset.UtcNow.Subtract(window).ToString("O");
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT COUNT(1) FROM "UserBehaviorEvents"
                WHERE lower("UserEmail") = lower(@ue)
                  AND "Outcome" = 'BlockedByRbac'
                  AND "CreatedAtUtc" >= @since;
                """;
            VinaDbUtil.AddParameter(cmd, "@ue", userEmail.Trim());
            VinaDbUtil.AddParameter(cmd, "@since", since);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        }, ct);
    }

    public async Task AddAlertAsync(BehaviorAlertDto alert, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(conn => InsertAlertInternalAsync(conn, alert, ct), ct);
    }

    public async Task<IReadOnlyList<BehaviorAlertDto>> ListAlertsAsync(string? status = null, int limit = 100, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var safeLimit = Math.Clamp(limit, 1, 500);
        return await _pool.ExecuteAsync(async conn =>
        {
            var where = "1 = 1";
            if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                where = "lower(\"Status\") = lower(@st)";
            }

            var list = new List<BehaviorAlertDto>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = string.Concat(
                "SELECT \"Id\",\"Severity\",\"RuleCode\",\"UserEmail\",\"AppCode\",\"Title\",\"Detail\",",
                "\"Status\",\"ResolvedBy\",\"ResolvedAtUtc\",\"CreatedAtUtc\" ",
                "FROM \"BehaviorAlerts\" ",
                "WHERE ", where, " ",
                "ORDER BY \"CreatedAtUtc\" DESC ",
                "LIMIT @lim;");
            if (where != "1 = 1") VinaDbUtil.AddParameter(cmd, "@st", status!.Trim());
            VinaDbUtil.AddParameter(cmd, "@lim", safeLimit);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadAlert(r));
            return list;
        }, ct);
    }

    public async Task<BehaviorAlertDto?> ResolveAlertAsync(string id, string status, string? note, string actorEmail, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var safeStatus = status.Trim() switch
        {
            var s when s.Equals("Resolved", StringComparison.OrdinalIgnoreCase) => "Resolved",
            var s when s.Equals("Dismissed", StringComparison.OrdinalIgnoreCase) => "Dismissed",
            var s when s.Equals("Investigating", StringComparison.OrdinalIgnoreCase) => "Investigating",
            _ => "Resolved"
        };

        return await _pool.ExecuteAsync(async conn =>
        {
            BehaviorAlertDto? cur = null;
            await using (var gCmd = conn.CreateCommand())
            {
                gCmd.CommandText = """
                    SELECT "Id","Severity","RuleCode","UserEmail","AppCode","Title","Detail",
                           "Status","ResolvedBy","ResolvedAtUtc","CreatedAtUtc"
                    FROM "BehaviorAlerts" WHERE "Id"=@id;
                    """;
                VinaDbUtil.AddParameter(gCmd, "@id", id);
                await using var gr = await gCmd.ExecuteReaderAsync(ct);
                if (await gr.ReadAsync(ct)) cur = ReadAlert(gr);
            }
            if (cur is null) return null;

            var nextDetail = string.IsNullOrWhiteSpace(note)
                ? cur.Detail
                : $"{cur.Detail} | Ghi chú xử lý ({actorEmail}): {note.Trim()}";

            await using var uCmd = conn.CreateCommand();
            uCmd.CommandText = """
                UPDATE "BehaviorAlerts"
                SET "Status"=@st, "Detail"=@dt, "ResolvedBy"=@rb, "ResolvedAtUtc"=@ra
                WHERE "Id"=@id;
                """;
            VinaDbUtil.AddParameter(uCmd, "@id", id);
            VinaDbUtil.AddParameter(uCmd, "@st", safeStatus);
            VinaDbUtil.AddParameter(uCmd, "@dt", nextDetail);
            VinaDbUtil.AddParameter(uCmd, "@rb", actorEmail);
            VinaDbUtil.AddParameter(uCmd, "@ra", now.ToString("O"));
            await uCmd.ExecuteNonQueryAsync(ct);

            return cur with { Status = safeStatus, Detail = nextDetail, ResolvedBy = actorEmail, ResolvedAtUtc = now };
        }, ct);
    }

    // ==================== DASHBOARD & NOTIFICATIONS ====================

    private async Task<List<(string App, bool Blocked, DateTime Day)>> ListOutcomesSinceAsync(DateTimeOffset since, CancellationToken ct) =>
        await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT \"AppCode\",\"Outcome\",\"CreatedAtUtc\" FROM \"UserBehaviorEvents\" WHERE \"CreatedAtUtc\" >= @since;";
            VinaDbUtil.AddParameter(cmd, "@since", since.ToUniversalTime().ToString("O"));
            var list = new List<(string, bool, DateTime)>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                if (r.GetString(1) is "Allowed" or "BlockedByRbac" or "BlockedSecurityGuard")
                    list.Add((r.GetString(0), r.GetString(1) != "Allowed", ParseNullableDto(r, 2)!.Value.ToOffset(TimeSpan.FromHours(7)).Date));
            return list;
        }, ct);

    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var apps = await ListAppsAsync(ct);
        var endpoints = await ListEndpointsAsync(ct: ct);
        var keys = await ListVaultKeysAsync(ct);
        var policies = await ListPoliciesAsync(ct: ct);
        var accounts = await ListAccountsAsync(ct);
        var alerts = await ListAlertsAsync(limit: 50, ct: ct);
        var events = await ListBehaviorEventsAsync(limit: 500, ct: ct);

        var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
        var events24h = events.Where(e => e.CreatedAtUtc >= cutoff).ToList();
        var highRisk24h = events24h.Count(e => e.RiskScore >= 65);
        var openAlerts = alerts.Count(a => a.Status is "Open" or "Investigating");
        var suspendedUsers = accounts.Count(a => a.IsChatbotSuspended);

        var appNameMap = apps.ToDictionary(a => a.AppCode, a => a.AppName, StringComparer.OrdinalIgnoreCase);
        var topApps = events24h
            .GroupBy(e => e.AppCode, StringComparer.OrdinalIgnoreCase)
            .Select(g => new TopAppStat(
                AppCode: g.Key,
                AppName: appNameMap.GetValueOrDefault(g.Key, g.Key),
                EventCount: g.Count(),
                BlockedCount: g.Count(x => x.Outcome is "BlockedByRbac" or "BlockedSecurityGuard"),
                AvgRiskScore: Math.Round(g.Average(x => x.RiskScore), 1)))
            .OrderByDescending(x => x.EventCount)
            .Take(8)
            .ToList();

        var firstDay = DateTimeOffset.UtcNow.AddHours(7).Date.AddDays(-6); // ngày theo giờ Việt Nam
        var week = await ListOutcomesSinceAsync(new DateTimeOffset(firstDay, TimeSpan.FromHours(7)), ct);

        var riskDist = new List<RiskBucketStat>
        {
            new("Thấp (0-30)", events24h.Count(e => e.RiskScore <= 30)),
            new("Trung bình (31-64)", events24h.Count(e => e.RiskScore is > 30 and <= 64)),
            new("Cao (65-84)", events24h.Count(e => e.RiskScore is >= 65 and <= 84)),
            new("Nghiêm trọng (85-100)", events24h.Count(e => e.RiskScore >= 85))
        };

        return new DashboardSummaryDto(
            TotalApps: apps.Count,
            TotalApis: endpoints.Count,
            ActiveKeys: keys.Count(k => k.IsActive),
            ActivePolicies: policies.Count(p => !p.IsSuspended),
            Events24h: events24h.Count,
            OpenAlerts: openAlerts,
            SuspendedUsers: suspendedUsers,
            HighRiskEvents24h: highRisk24h,
            RecentAlerts: alerts.Take(6).ToList(),
            TopApps: topApps,
            RiskDistribution: riskDist,
            Assistants7d: week.GroupBy(e => e.App, StringComparer.OrdinalIgnoreCase)
                .Select(g => new AssistantWeekStat(g.Key, appNameMap.GetValueOrDefault(g.Key, g.Key), g.Count(e => !e.Blocked), g.Count(e => e.Blocked)))
                .OrderByDescending(a => a.Answered).ThenByDescending(a => a.Blocked).ThenBy(a => a.AppCode).ToList(),
            Days7d: Enumerable.Range(0, 7).Select(i => firstDay.AddDays(i))
                .Select(d => new DayStat(d.ToString("yyyy-MM-dd"), week.Count(e => e.Day == d && !e.Blocked), week.Count(e => e.Day == d && e.Blocked))).ToList());
    }

    public async Task<NotificationFeedResponse> GetNotificationFeedAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var alerts = await ListAlertsAsync(limit: 20, ct: ct);
        var history = await ListRbacHistoryAsync(limit: 15, ct: ct);

        var items = new List<NotificationFeedItem>();
        foreach (var al in alerts.Where(a => a.Status is "Open" or "Investigating").Take(10))
        {
            items.Add(new NotificationFeedItem(
                Id: $"notif-al-{al.Id}",
                Category: "SecurityAlert",
                Severity: al.Severity,
                Title: al.Title,
                Detail: al.Detail,
                UserEmail: al.UserEmail,
                AppCode: al.AppCode,
                Link: "/monitor",
                CreatedAtUtc: al.CreatedAtUtc));
        }

        foreach (var h in history.Take(10))
        {
            items.Add(new NotificationFeedItem(
                Id: $"notif-rh-{h.Id}",
                Category: "RbacChange",
                Severity: h.ActionType.Contains("SUSPEND", StringComparison.OrdinalIgnoreCase) ? "High" : "Info",
                Title: $"RBAC [{h.ActionType}] -> {h.TargetSubject}",
                Detail: $"{h.Reason} (thực hiện bởi {h.ActorEmail})",
                UserEmail: h.ActorEmail,
                AppCode: "MiniCopilotHub",
                Link: "/rbac",
                CreatedAtUtc: h.CreatedAtUtc));
        }

        return new NotificationFeedResponse(items.OrderByDescending(i => i.CreatedAtUtc).Take(20).ToList());
    }

    // ==================== MCP ACCESS TOKENS ====================

    public async Task<IReadOnlyList<McpAccessTokenRecord>> ListMcpTokensAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            var list = new List<McpAccessTokenRecord>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","Name","RecipientEmail","TokenPrefix","TokenHashSha256","EncryptedToken",
                       "AllowedApps","AllowedMethods","AllowedRoles","MaxCalls","UsedCalls",
                       "ExpiresAtUtc","IsRevoked","RevokedReason","LastUsedAtUtc","CreatedBy","CreatedAtUtc"
                FROM "McpAccessTokens"
                ORDER BY "CreatedAtUtc" DESC;
                """;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadMcpToken(r));
            return list;
        }, ct);
    }

    public async Task<McpAccessTokenRecord?> GetMcpTokenByIdAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","Name","RecipientEmail","TokenPrefix","TokenHashSha256","EncryptedToken",
                       "AllowedApps","AllowedMethods","AllowedRoles","MaxCalls","UsedCalls",
                       "ExpiresAtUtc","IsRevoked","RevokedReason","LastUsedAtUtc","CreatedBy","CreatedAtUtc"
                FROM "McpAccessTokens" WHERE "Id" = @id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadMcpToken(r) : null;
        }, ct);
    }

    public async Task<McpAccessTokenRecord?> GetMcpTokenByHashAsync(string tokenHashSha256, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT "Id","Name","RecipientEmail","TokenPrefix","TokenHashSha256","EncryptedToken",
                       "AllowedApps","AllowedMethods","AllowedRoles","MaxCalls","UsedCalls",
                       "ExpiresAtUtc","IsRevoked","RevokedReason","LastUsedAtUtc","CreatedBy","CreatedAtUtc"
                FROM "McpAccessTokens" WHERE "TokenHashSha256" = @hash;
                """;
            VinaDbUtil.AddParameter(cmd, "@hash", tokenHashSha256);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadMcpToken(r) : null;
        }, ct);
    }

    public async Task InsertMcpTokenAsync(McpAccessTokenRecord rec, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        await _pool.ExecuteAsync(conn => InsertMcpTokenInternalAsync(conn, rec, ct), ct);
    }

    public async Task<McpAccessTokenRecord?> UpdateMcpTokenExpiryAsync(string id, DateTimeOffset newExpiresAtUtc, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var updated = await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "McpAccessTokens"
                SET "ExpiresAtUtc" = @exp
                WHERE "Id" = @id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            VinaDbUtil.AddParameter(cmd, "@exp", newExpiresAtUtc.ToUniversalTime().ToString("O"));
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }, ct);

        return updated ? await GetMcpTokenByIdAsync(id, ct) : null;
    }

    public async Task<McpAccessTokenRecord?> RevokeMcpTokenAsync(string id, string? reason, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var updated = await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "McpAccessTokens"
                SET "IsRevoked" = 1, "RevokedReason" = @reason
                WHERE "Id" = @id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            VinaDbUtil.AddParameter(cmd, "@reason", reason);
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }, ct);

        return updated ? await GetMcpTokenByIdAsync(id, ct) : null;
    }

    public async Task<McpAccessTokenRecord?> IncrementMcpTokenUsageAsync(string id, DateTimeOffset usedAtUtc, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        var updated = await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "McpAccessTokens"
                SET "UsedCalls" = "UsedCalls" + 1, "LastUsedAtUtc" = @ts
                WHERE "Id" = @id;
                """;
            VinaDbUtil.AddParameter(cmd, "@id", id);
            VinaDbUtil.AddParameter(cmd, "@ts", usedAtUtc.ToUniversalTime().ToString("O"));
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }, ct);

        return updated ? await GetMcpTokenByIdAsync(id, ct) : null;
    }

    public async Task<bool> DeleteMcpTokenAsync(string id, CancellationToken ct = default)
    {
        await EnsureSchemaAndSeedAsync(ct);
        return await _pool.ExecuteAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """DELETE FROM "McpAccessTokens" WHERE "Id" = @id;""";
            VinaDbUtil.AddParameter(cmd, "@id", id);
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }, ct);
    }

    // ==================== INTERNAL HELPERS ====================

    private static async Task InsertVaultKeyInternalAsync(DbConnection conn, VaultKeyRecord k, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "VaultKeys"
            ("Id","Name","KeyType","Provider","AppCode","EncryptedSecret","MaskedKey","EndpointUrl","ModelName",
             "Priority","RateLimitPerMin","IsActive","Status","LastTestedAtUtc","LastTestStatus","RotatedAtUtc","UpdatedBy","UpdatedAtUtc")
            VALUES (@id,@name,@kt,@prov,@app,@enc,@mask,@url,@model,@prio,@rl,@act,@st,@lt,@lts,@rot,@uby,@uat);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", k.Id);
        VinaDbUtil.AddParameter(cmd, "@name", k.Name);
        VinaDbUtil.AddParameter(cmd, "@kt", k.KeyType);
        VinaDbUtil.AddParameter(cmd, "@prov", k.Provider);
        VinaDbUtil.AddParameter(cmd, "@app", k.AppCode);
        VinaDbUtil.AddParameter(cmd, "@enc", k.EncryptedSecret);
        VinaDbUtil.AddParameter(cmd, "@mask", k.MaskedKey);
        VinaDbUtil.AddParameter(cmd, "@url", k.EndpointUrl);
        VinaDbUtil.AddParameter(cmd, "@model", k.ModelName);
        VinaDbUtil.AddParameter(cmd, "@prio", k.Priority);
        VinaDbUtil.AddParameter(cmd, "@rl", k.RateLimitPerMin);
        VinaDbUtil.AddParameter(cmd, "@act", k.IsActive ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@st", k.Status);
        VinaDbUtil.AddParameter(cmd, "@lt", k.LastTestedAtUtc?.ToString("O"));
        VinaDbUtil.AddParameter(cmd, "@lts", k.LastTestStatus);
        VinaDbUtil.AddParameter(cmd, "@rot", k.RotatedAtUtc?.ToString("O"));
        VinaDbUtil.AddParameter(cmd, "@uby", k.UpdatedBy);
        VinaDbUtil.AddParameter(cmd, "@uat", k.UpdatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpsertAppInternalAsync(DbConnection conn, RegisteredAppDto a, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "RegisteredApps" ("AppCode","AppName","Category","BaseUrl","SyncStatus","LastSyncedAtUtc","IsActive")
            VALUES (@code,@name,@cat,@url,@st,@ts,@act)
            ON CONFLICT("AppCode") DO UPDATE SET
                "AppName"=excluded."AppName",
                "Category"=excluded."Category",
                "BaseUrl"=excluded."BaseUrl",
                "SyncStatus"=excluded."SyncStatus",
                "LastSyncedAtUtc"=excluded."LastSyncedAtUtc",
                "IsActive"=excluded."IsActive";
            """;
        VinaDbUtil.AddParameter(cmd, "@code", a.AppCode);
        VinaDbUtil.AddParameter(cmd, "@name", a.AppName);
        VinaDbUtil.AddParameter(cmd, "@cat", a.Category);
        VinaDbUtil.AddParameter(cmd, "@url", a.BaseUrl);
        VinaDbUtil.AddParameter(cmd, "@st", a.SyncStatus);
        VinaDbUtil.AddParameter(cmd, "@ts", a.LastSyncedAtUtc?.ToString("O"));
        VinaDbUtil.AddParameter(cmd, "@act", a.IsActive ? 1 : 0);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertEndpointInternalAsync(DbConnection conn, ApiEndpointCitationDto ep, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "ApiEndpointCitations"
            ("Id","AppCode","HttpMethod","RouteTemplate","ControllerAction","DisplayName","FunctionCitation",
             "SourceReference","ParametersSchemaJson","SamplePayloadJson","RequiredRoles","RiskLevel",
             "RequiresConfirmation","Enabled","UpdatedAtUtc")
            VALUES (@id,@app,@m,@rt,@ca,@dn,@fc,@sr,@ps,@sp,@rr,@rk,@rc,@en,@uat);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", ep.Id);
        VinaDbUtil.AddParameter(cmd, "@app", ep.AppCode);
        VinaDbUtil.AddParameter(cmd, "@m", ep.HttpMethod);
        VinaDbUtil.AddParameter(cmd, "@rt", ep.RouteTemplate);
        VinaDbUtil.AddParameter(cmd, "@ca", ep.ControllerAction);
        VinaDbUtil.AddParameter(cmd, "@dn", ep.DisplayName);
        VinaDbUtil.AddParameter(cmd, "@fc", ep.FunctionCitation);
        VinaDbUtil.AddParameter(cmd, "@sr", ep.SourceReference);
        VinaDbUtil.AddParameter(cmd, "@ps", ep.ParametersSchemaJson);
        VinaDbUtil.AddParameter(cmd, "@sp", ep.SamplePayloadJson);
        VinaDbUtil.AddParameter(cmd, "@rr", ep.RequiredRoles);
        VinaDbUtil.AddParameter(cmd, "@rk", ep.RiskLevel);
        VinaDbUtil.AddParameter(cmd, "@rc", ep.RequiresConfirmation ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@en", ep.Enabled ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@uat", ep.UpdatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertPolicyInternalAsync(DbConnection conn, ChatbotRbacPolicyDto p, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "ChatbotRbacPolicies"
            ("Id","SubjectType","SubjectKey","DisplayName","AppScope","AllowedMethods","AllowedApiPatterns",
             "DeniedApiPatterns","DailyQuota","RequireConfirmForWrites","IsSuspended","SuspendReason","UpdatedBy","UpdatedAtUtc")
            VALUES (@id,@st,@sk,@dn,@as,@am,@ap,@dp,@dq,@rcw,@susp,@sr,@uby,@uat);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", p.Id);
        VinaDbUtil.AddParameter(cmd, "@st", p.SubjectType);
        VinaDbUtil.AddParameter(cmd, "@sk", p.SubjectKey);
        VinaDbUtil.AddParameter(cmd, "@dn", p.DisplayName);
        VinaDbUtil.AddParameter(cmd, "@as", p.AppScope);
        VinaDbUtil.AddParameter(cmd, "@am", p.AllowedMethods);
        VinaDbUtil.AddParameter(cmd, "@ap", p.AllowedApiPatterns);
        VinaDbUtil.AddParameter(cmd, "@dp", p.DeniedApiPatterns);
        VinaDbUtil.AddParameter(cmd, "@dq", p.DailyQuota);
        VinaDbUtil.AddParameter(cmd, "@rcw", p.RequireConfirmForWrites ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@susp", p.IsSuspended ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@sr", p.SuspendReason);
        VinaDbUtil.AddParameter(cmd, "@uby", p.UpdatedBy);
        VinaDbUtil.AddParameter(cmd, "@uat", p.UpdatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpsertAccountInternalAsync(DbConnection conn, ManagedAccountDto a, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "ManagedAccounts"
            ("Email","FullName","Roles","TenantId","Status","IsChatbotSuspended","SuspendReason","RiskScore","LastActiveAtUtc")
            VALUES (@em,@fn,@ro,@tn,@st,@susp,@sr,@rk,@la)
            ON CONFLICT("Email") DO UPDATE SET
                "FullName"=excluded."FullName",
                "Roles"=excluded."Roles",
                "TenantId"=excluded."TenantId",
                "Status"=excluded."Status",
                "IsChatbotSuspended"=excluded."IsChatbotSuspended",
                "SuspendReason"=excluded."SuspendReason",
                "RiskScore"=excluded."RiskScore",
                "LastActiveAtUtc"=excluded."LastActiveAtUtc";
            """;
        VinaDbUtil.AddParameter(cmd, "@em", a.Email.Trim().ToLowerInvariant());
        VinaDbUtil.AddParameter(cmd, "@fn", a.FullName);
        VinaDbUtil.AddParameter(cmd, "@ro", a.Roles);
        VinaDbUtil.AddParameter(cmd, "@tn", a.TenantId);
        VinaDbUtil.AddParameter(cmd, "@st", a.Status);
        VinaDbUtil.AddParameter(cmd, "@susp", a.IsChatbotSuspended ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@sr", a.SuspendReason);
        VinaDbUtil.AddParameter(cmd, "@rk", a.RiskScore);
        VinaDbUtil.AddParameter(cmd, "@la", a.LastActiveAtUtc?.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertHistoryInternalAsync(DbConnection conn, RbacChangeHistoryDto h, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "RbacChangeHistory"
            ("Id","ActorEmail","TargetSubject","ActionType","BeforeJson","AfterJson","Reason","CreatedAtUtc")
            VALUES (@id,@ae,@ts,@at,@bj,@aj,@rs,@ca);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", h.Id);
        VinaDbUtil.AddParameter(cmd, "@ae", h.ActorEmail);
        VinaDbUtil.AddParameter(cmd, "@ts", h.TargetSubject);
        VinaDbUtil.AddParameter(cmd, "@at", h.ActionType);
        VinaDbUtil.AddParameter(cmd, "@bj", h.BeforeJson);
        VinaDbUtil.AddParameter(cmd, "@aj", h.AfterJson);
        VinaDbUtil.AddParameter(cmd, "@rs", h.Reason);
        VinaDbUtil.AddParameter(cmd, "@ca", h.CreatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertBehaviorEventInternalAsync(DbConnection conn, UserBehaviorEventDto ev, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "UserBehaviorEvents"
            ("Id","UserEmail","UserRoles","TenantId","AppCode","PromptText","TargetApi","HttpMethod",
             "Outcome","RiskScore","AnomalyTag","LatencyMs","IpAddress","CreatedAtUtc")
            VALUES (@id,@ue,@ur,@tn,@app,@pt,@ta,@hm,@out,@rk,@at,@lm,@ip,@ca);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", ev.Id);
        VinaDbUtil.AddParameter(cmd, "@ue", ev.UserEmail.Trim().ToLowerInvariant());
        VinaDbUtil.AddParameter(cmd, "@ur", ev.UserRoles);
        VinaDbUtil.AddParameter(cmd, "@tn", ev.TenantId);
        VinaDbUtil.AddParameter(cmd, "@app", ev.AppCode);
        VinaDbUtil.AddParameter(cmd, "@pt", ev.PromptText);
        VinaDbUtil.AddParameter(cmd, "@ta", ev.TargetApi);
        VinaDbUtil.AddParameter(cmd, "@hm", ev.HttpMethod);
        VinaDbUtil.AddParameter(cmd, "@out", ev.Outcome);
        VinaDbUtil.AddParameter(cmd, "@rk", ev.RiskScore);
        VinaDbUtil.AddParameter(cmd, "@at", ev.AnomalyTag);
        VinaDbUtil.AddParameter(cmd, "@lm", ev.LatencyMs);
        VinaDbUtil.AddParameter(cmd, "@ip", ev.IpAddress);
        VinaDbUtil.AddParameter(cmd, "@ca", ev.CreatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertAlertInternalAsync(DbConnection conn, BehaviorAlertDto a, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "BehaviorAlerts"
            ("Id","Severity","RuleCode","UserEmail","AppCode","Title","Detail","Status","ResolvedBy","ResolvedAtUtc","CreatedAtUtc")
            VALUES (@id,@sev,@rc,@ue,@app,@ti,@dt,@st,@rb,@ra,@ca);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", a.Id);
        VinaDbUtil.AddParameter(cmd, "@sev", a.Severity);
        VinaDbUtil.AddParameter(cmd, "@rc", a.RuleCode);
        VinaDbUtil.AddParameter(cmd, "@ue", a.UserEmail.Trim().ToLowerInvariant());
        VinaDbUtil.AddParameter(cmd, "@app", a.AppCode);
        VinaDbUtil.AddParameter(cmd, "@ti", a.Title);
        VinaDbUtil.AddParameter(cmd, "@dt", a.Detail);
        VinaDbUtil.AddParameter(cmd, "@st", a.Status);
        VinaDbUtil.AddParameter(cmd, "@rb", a.ResolvedBy);
        VinaDbUtil.AddParameter(cmd, "@ra", a.ResolvedAtUtc?.ToString("O"));
        VinaDbUtil.AddParameter(cmd, "@ca", a.CreatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertMcpTokenInternalAsync(DbConnection conn, McpAccessTokenRecord t, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO "McpAccessTokens"
            ("Id","Name","RecipientEmail","TokenPrefix","TokenHashSha256","EncryptedToken",
             "AllowedApps","AllowedMethods","AllowedRoles","MaxCalls","UsedCalls",
             "ExpiresAtUtc","IsRevoked","RevokedReason","LastUsedAtUtc","CreatedBy","CreatedAtUtc")
            VALUES (@id,@name,@rem,@pref,@hash,@enc,@apps,@meth,@roles,@max,@used,@exp,@rev,@rr,@lu,@cby,@cat);
            """;
        VinaDbUtil.AddParameter(cmd, "@id", t.Id);
        VinaDbUtil.AddParameter(cmd, "@name", t.Name);
        VinaDbUtil.AddParameter(cmd, "@rem", t.RecipientEmail);
        VinaDbUtil.AddParameter(cmd, "@pref", t.TokenPrefix);
        VinaDbUtil.AddParameter(cmd, "@hash", t.TokenHashSha256);
        VinaDbUtil.AddParameter(cmd, "@enc", t.EncryptedToken);
        VinaDbUtil.AddParameter(cmd, "@apps", t.AllowedApps);
        VinaDbUtil.AddParameter(cmd, "@meth", t.AllowedMethods);
        VinaDbUtil.AddParameter(cmd, "@roles", t.AllowedRoles);
        VinaDbUtil.AddParameter(cmd, "@max", t.MaxCalls);
        VinaDbUtil.AddParameter(cmd, "@used", t.UsedCalls);
        VinaDbUtil.AddParameter(cmd, "@exp", t.ExpiresAtUtc.ToUniversalTime().ToString("O"));
        VinaDbUtil.AddParameter(cmd, "@rev", t.IsRevoked ? 1 : 0);
        VinaDbUtil.AddParameter(cmd, "@rr", t.RevokedReason);
        VinaDbUtil.AddParameter(cmd, "@lu", t.LastUsedAtUtc?.ToUniversalTime().ToString("O"));
        VinaDbUtil.AddParameter(cmd, "@cby", t.CreatedBy);
        VinaDbUtil.AddParameter(cmd, "@cat", t.CreatedAtUtc.ToUniversalTime().ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static McpAccessTokenRecord ReadMcpToken(DbDataReader r) => new(
        Id: r.GetString(0),
        Name: r.GetString(1),
        RecipientEmail: r.GetString(2),
        TokenPrefix: r.GetString(3),
        TokenHashSha256: r.GetString(4),
        EncryptedToken: r.GetString(5),
        AllowedApps: r.GetString(6),
        AllowedMethods: r.GetString(7),
        AllowedRoles: r.GetString(8),
        MaxCalls: Convert.ToInt32(r.GetValue(9)),
        UsedCalls: Convert.ToInt32(r.GetValue(10)),
        ExpiresAtUtc: ParseDto(r.GetString(11)),
        IsRevoked: Convert.ToInt32(r.GetValue(12)) == 1,
        RevokedReason: r.IsDBNull(13) ? null : r.GetString(13),
        LastUsedAtUtc: ParseNullableDto(r, 14),
        CreatedBy: r.GetString(15),
        CreatedAtUtc: ParseDto(r.GetString(16)));

    private static VaultKeyRecord ReadVaultKey(DbDataReader r) => new(
        Id: r.GetString(0),
        Name: r.GetString(1),
        KeyType: r.GetString(2),
        Provider: r.GetString(3),
        AppCode: r.GetString(4),
        EncryptedSecret: r.GetString(5),
        MaskedKey: r.GetString(6),
        EndpointUrl: r.IsDBNull(7) ? null : r.GetString(7),
        ModelName: r.IsDBNull(8) ? null : r.GetString(8),
        Priority: Convert.ToInt32(r.GetValue(9)),
        RateLimitPerMin: Convert.ToInt32(r.GetValue(10)),
        IsActive: Convert.ToInt32(r.GetValue(11)) == 1,
        Status: r.GetString(12),
        LastTestedAtUtc: ParseNullableDto(r, 13),
        LastTestStatus: r.IsDBNull(14) ? null : r.GetString(14),
        RotatedAtUtc: ParseNullableDto(r, 15),
        UpdatedBy: r.GetString(16),
        UpdatedAtUtc: ParseDto(r.GetString(17)));

    private static ApiEndpointCitationDto ReadEndpoint(DbDataReader r) => new(
        Id: r.GetString(0),
        AppCode: r.GetString(1),
        HttpMethod: r.GetString(2),
        RouteTemplate: r.GetString(3),
        ControllerAction: r.GetString(4),
        DisplayName: r.GetString(5),
        FunctionCitation: r.GetString(6),
        SourceReference: r.GetString(7),
        ParametersSchemaJson: r.GetString(8),
        SamplePayloadJson: r.GetString(9),
        RequiredRoles: r.GetString(10),
        RiskLevel: r.GetString(11),
        RequiresConfirmation: Convert.ToInt32(r.GetValue(12)) == 1,
        Enabled: Convert.ToInt32(r.GetValue(13)) == 1,
        UpdatedAtUtc: ParseDto(r.GetString(14)));

    private static ChatbotRbacPolicyDto ReadPolicy(DbDataReader r) => new(
        Id: r.GetString(0),
        SubjectType: r.GetString(1),
        SubjectKey: r.GetString(2),
        DisplayName: r.GetString(3),
        AppScope: r.GetString(4),
        AllowedMethods: r.GetString(5),
        AllowedApiPatterns: r.GetString(6),
        DeniedApiPatterns: r.GetString(7),
        DailyQuota: Convert.ToInt32(r.GetValue(8)),
        RequireConfirmForWrites: Convert.ToInt32(r.GetValue(9)) == 1,
        IsSuspended: Convert.ToInt32(r.GetValue(10)) == 1,
        SuspendReason: r.IsDBNull(11) ? null : r.GetString(11),
        UpdatedBy: r.GetString(12),
        UpdatedAtUtc: ParseDto(r.GetString(13)));

    private static UserBehaviorEventDto ReadBehaviorEvent(DbDataReader r) => new(
        Id: r.GetString(0),
        UserEmail: r.GetString(1),
        UserRoles: r.GetString(2),
        TenantId: r.GetString(3),
        AppCode: r.GetString(4),
        PromptText: r.GetString(5),
        TargetApi: r.GetString(6),
        HttpMethod: r.GetString(7),
        Outcome: r.GetString(8),
        RiskScore: Convert.ToInt32(r.GetValue(9)),
        AnomalyTag: r.IsDBNull(10) ? null : r.GetString(10),
        LatencyMs: Convert.ToInt32(r.GetValue(11)),
        IpAddress: r.IsDBNull(12) ? null : r.GetString(12),
        CreatedAtUtc: ParseDto(r.GetString(13)));

    private static BehaviorAlertDto ReadAlert(DbDataReader r) => new(
        Id: r.GetString(0),
        Severity: r.GetString(1),
        RuleCode: r.GetString(2),
        UserEmail: r.GetString(3),
        AppCode: r.GetString(4),
        Title: r.GetString(5),
        Detail: r.GetString(6),
        Status: r.GetString(7),
        ResolvedBy: r.IsDBNull(8) ? null : r.GetString(8),
        ResolvedAtUtc: ParseNullableDto(r, 9),
        CreatedAtUtc: ParseDto(r.GetString(10)));

    private static DateTimeOffset ParseDto(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;

    private static DateTimeOffset? ParseNullableDto(DbDataReader r, int idx) =>
        r.IsDBNull(idx) || string.IsNullOrWhiteSpace(r.GetString(idx)) ? null : ParseDto(r.GetString(idx));

    public ValueTask DisposeAsync() => _pool.DisposeAsync();
}
