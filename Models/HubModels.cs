namespace MiniCopilotHub.Models;

// ============ Auth ============

public sealed record HubLoginRequest(
    string Email,
    string FullName,
    string? Phone,
    string? Role,
    string? Password,
    bool ConsentProfileAndLogin = true,
    bool ConsentPreferencesAndAiHistory = true);

public sealed record HubSessionInfo(
    bool Authenticated,
    string UserId,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles,
    bool ConsentTier1,
    bool ConsentTier2,
    string PolicyVersion,
    string? Tenant);

// ============ Dashboard & Notifications ============

public sealed record TopAppStat(
    string AppCode,
    string AppName,
    int EventCount,
    int BlockedCount,
    double AvgRiskScore);

public sealed record RiskBucketStat(
    string Bucket,
    int Count);

public sealed record DashboardSummaryDto(
    int TotalApps,
    int TotalApis,
    int ActiveKeys,
    int ActivePolicies,
    int Events24h,
    int OpenAlerts,
    int SuspendedUsers,
    int HighRiskEvents24h,
    IReadOnlyList<BehaviorAlertDto> RecentAlerts,
    IReadOnlyList<TopAppStat> TopApps,
    IReadOnlyList<RiskBucketStat> RiskDistribution,
    IReadOnlyList<AssistantWeekStat> Assistants7d,
    IReadOnlyList<DayStat> Days7d,
    bool CanSeePeople = true);

public sealed record AssistantWeekStat(string AppCode, string AppName, int Answered, int Blocked);

public sealed record DayStat(string Date, int Answered, int Blocked);

public sealed record NotificationFeedItem(
    string Id,
    string Category,
    string Severity,
    string Title,
    string Detail,
    string? UserEmail,
    string? AppCode,
    string? Link,
    DateTimeOffset CreatedAtUtc);

public sealed record NotificationFeedResponse(
    IReadOnlyList<NotificationFeedItem> Items);

// ============ Vault (Encrypted Token & AI API Key Store) ============

public sealed record VaultKeyRecord(
    string Id,
    string Name,
    string KeyType,
    string Provider,
    string AppCode,
    string EncryptedSecret,
    string MaskedKey,
    string? EndpointUrl,
    string? ModelName,
    int Priority,
    int RateLimitPerMin,
    bool IsActive,
    string Status,
    DateTimeOffset? LastTestedAtUtc,
    string? LastTestStatus,
    DateTimeOffset? RotatedAtUtc,
    string UpdatedBy,
    DateTimeOffset UpdatedAtUtc);

public sealed record VaultKeyDto(
    string Id,
    string Name,
    string KeyType,
    string Provider,
    string AppCode,
    string MaskedKey,
    string? EndpointUrl,
    string? ModelName,
    int Priority,
    int RateLimitPerMin,
    bool IsActive,
    string Status,
    DateTimeOffset? LastTestedAtUtc,
    string? LastTestStatus,
    DateTimeOffset? RotatedAtUtc,
    string UpdatedBy,
    DateTimeOffset UpdatedAtUtc);

public sealed record CreateVaultKeyRequest(
    string Name,
    string KeyType,
    string Provider,
    string? AppCode,
    string? RawSecret,
    string? EndpointUrl,
    string? ModelName,
    int? Priority,
    int? RateLimitPerMin,
    bool? IsActive);

public sealed record UpdateVaultKeyRequest(
    string? Name,
    string? KeyType,
    string? Provider,
    string? AppCode,
    string? RawSecret,
    string? EndpointUrl,
    string? ModelName,
    int? Priority,
    int? RateLimitPerMin,
    bool? IsActive);

public sealed record VaultTestResult(
    string Id,
    bool Success,
    string Status,
    string Detail,
    DateTimeOffset TestedAtUtc);

// ============ Multi-Source API & Function Citation Registry ============

public sealed record RegisteredAppDto(
    string AppCode,
    string AppName,
    string Category,
    string BaseUrl,
    string SyncStatus,
    int EndpointCount,
    DateTimeOffset? LastSyncedAtUtc,
    bool IsActive);

public sealed record UpsertAppRequest(
    string AppCode,
    string AppName,
    string? Category,
    string BaseUrl,
    bool? IsActive);

public sealed record ApiEndpointCitationDto(
    string Id,
    string AppCode,
    string HttpMethod,
    string RouteTemplate,
    string ControllerAction,
    string DisplayName,
    string FunctionCitation,
    string SourceReference,
    string ParametersSchemaJson,
    string SamplePayloadJson,
    string RequiredRoles,
    string RiskLevel,
    bool RequiresConfirmation,
    bool Enabled,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertApiEndpointRequest(
    string AppCode,
    string HttpMethod,
    string RouteTemplate,
    string? ControllerAction,
    string DisplayName,
    string FunctionCitation,
    string? SourceReference,
    string? ParametersSchemaJson,
    string? SamplePayloadJson,
    string? RequiredRoles,
    string? RiskLevel,
    bool? RequiresConfirmation,
    bool? Enabled);

public sealed record SyncAppResult(
    string AppCode,
    string BaseUrl,
    string SyncStatus,
    int DiscoveredCount,
    int AddedCount,
    int UpdatedCount,
    string Message,
    DateTimeOffset SyncedAtUtc);

public sealed record ApiCitationSearchHit(
    ApiEndpointCitationDto Endpoint,
    int Score,
    string MatchReason);

// ============ Chatbot RBAC & Managed Accounts ============

public sealed record ChatbotRbacPolicyDto(
    string Id,
    string SubjectType,
    string SubjectKey,
    string DisplayName,
    string AppScope,
    string AllowedMethods,
    string AllowedApiPatterns,
    string DeniedApiPatterns,
    int DailyQuota,
    bool RequireConfirmForWrites,
    bool IsSuspended,
    string? SuspendReason,
    string UpdatedBy,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertRbacPolicyRequest(
    string SubjectType,
    string SubjectKey,
    string DisplayName,
    string? AppScope,
    string? AllowedMethods,
    string? AllowedApiPatterns,
    string? DeniedApiPatterns,
    int? DailyQuota,
    bool? RequireConfirmForWrites,
    bool? IsSuspended,
    string? SuspendReason);

public sealed record RbacEvaluateRequest(
    string? Email,
    IReadOnlyList<string>? Roles,
    string AppCode,
    string HttpMethod,
    string RouteTemplate);

public sealed record RbacEvaluateResponse(
    bool Allowed,
    string Reason,
    bool RequiresConfirmation,
    string? MatchedPolicyId,
    string RiskLevel);

public sealed record ManagedAccountDto(
    string Email,
    string FullName,
    string Roles,
    string TenantId,
    string Status,
    bool IsChatbotSuspended,
    string? SuspendReason,
    int RiskScore,
    int Calls24h,
    int Denied24h,
    DateTimeOffset? LastActiveAtUtc);

public sealed record AssignAccountRoleRequest(
    string Roles,
    string? AppScope,
    string? Reason);

public sealed record RbacChangeHistoryDto(
    string Id,
    string ActorEmail,
    string TargetSubject,
    string ActionType,
    string BeforeJson,
    string AfterJson,
    string Reason,
    DateTimeOffset CreatedAtUtc);

// ============ Behavior Monitoring & Anomaly Alerts ============

public sealed record UserBehaviorEventDto(
    string Id,
    string UserEmail,
    string UserRoles,
    string TenantId,
    string AppCode,
    string PromptText,
    string TargetApi,
    string HttpMethod,
    string Outcome,
    int RiskScore,
    string? AnomalyTag,
    int LatencyMs,
    string? IpAddress,
    DateTimeOffset CreatedAtUtc);

public sealed record IngestBehaviorEventRequest(
    string UserEmail,
    string? UserRoles,
    string? TenantId,
    string AppCode,
    string PromptText,
    string? TargetApi,
    string? HttpMethod,
    string Outcome,
    int? RiskScore,
    string? AnomalyTag,
    int? LatencyMs,
    string? IpAddress);

public sealed record BehaviorAlertDto(
    string Id,
    string Severity,
    string RuleCode,
    string UserEmail,
    string AppCode,
    string Title,
    string Detail,
    string Status,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record ResolveAlertRequest(
    string Status,
    string? Note);

public sealed record SuspendUserRequest(
    string? Reason);

// ============ Expiring Shareable MCP Access Tokens & MCP Server ============

public sealed record McpAccessTokenRecord(
    string Id,
    string Name,
    string RecipientEmail,
    string TokenPrefix,
    string TokenHashSha256,
    string EncryptedToken,
    string AllowedApps,
    string AllowedMethods,
    string AllowedRoles,
    int MaxCalls,
    int UsedCalls,
    DateTimeOffset ExpiresAtUtc,
    bool IsRevoked,
    string? RevokedReason,
    DateTimeOffset? LastUsedAtUtc,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc);

public sealed record McpAccessTokenDto(
    string Id,
    string Name,
    string RecipientEmail,
    string TokenPrefix,
    string MaskedToken,
    string AllowedApps,
    string AllowedMethods,
    string AllowedRoles,
    int MaxCalls,
    int UsedCalls,
    DateTimeOffset ExpiresAtUtc,
    long RemainingSeconds,
    string Status,
    bool IsRevoked,
    string? RevokedReason,
    DateTimeOffset? LastUsedAtUtc,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateMcpTokenRequest(
    string Name,
    string? RecipientEmail,
    string? AllowedApps,
    string? AllowedMethods,
    string? AllowedRoles,
    int? MaxCalls,
    int? ExpiresInMinutes,
    DateTimeOffset? ExpiresAtUtc);

public sealed record McpShareBundleDto(
    string TokenId,
    string Name,
    string RecipientEmail,
    string RawToken,
    string MaskedToken,
    string Status,
    DateTimeOffset ExpiresAtUtc,
    long RemainingSeconds,
    string AllowedApps,
    string AllowedMethods,
    string AllowedRoles,
    int MaxCalls,
    int UsedCalls,
    string WebChatLink,
    string McpEndpointUrl,
    string McpClientConfigJson);

public sealed record CreateMcpTokenResponse(
    McpAccessTokenDto Token,
    string RawToken,
    string WebChatLink,
    string McpEndpointUrl,
    string McpClientConfigJson);

public sealed record ExtendMcpTokenRequest(
    int? ExtendMinutes,
    DateTimeOffset? NewExpiresAtUtc,
    string? Reason);

public sealed record RevokeMcpTokenRequest(
    string? Reason);

public sealed record McpTokenValidationResult(
    bool IsValid,
    int HttpStatusCode,
    string? ErrorCode,
    string? ErrorMessage,
    McpAccessTokenRecord? Token);
