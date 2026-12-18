using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using MiniCopilotHub.Data;
using MiniCopilotHub.Models;
using MiniCopilotHub.Services;
using VinaCore.Core;
using VinaCore.Core.Auth;
using VinaCore.Core.Consent;
using VinaCore.Core.Copilot;
using VinaCore.Core.Data;

JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "8080"}");

static string ResolveConn(IConfiguration cfg) =>
    Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? cfg["CONNECTION_STRING"]
    ?? cfg.GetConnectionString("DefaultConnection")
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
    ?? "Data Source=minicopilothub.db";

var initialConnStr = ResolveConn(builder.Configuration);

builder.Services.AddSingleton<VaultCryptoService>();
builder.Services.AddSingleton(sp =>
{
    var conn = ResolveConn(sp.GetRequiredService<IConfiguration>());
    var crypto = sp.GetRequiredService<VaultCryptoService>();
    return new CopilotHubStore(conn, crypto);
});
builder.Services.AddSingleton<ChatbotRbacService>();
builder.Services.AddSingleton<BehaviorMonitorService>();
builder.Services.AddSingleton<RegistrySyncService>();
builder.Services.AddSingleton<HubAuthService>();
builder.Services.AddSingleton<McpTokenService>();

builder.Services.AddHttpClient();
builder.Services.AddHttpClient("RegistrySync", c => c.Timeout = TimeSpan.FromSeconds(6));
builder.Services.AddHttpClient("RegisteredAppProxy", c => c.Timeout = TimeSpan.FromSeconds(6));

builder.Services.AddControllers().AddJsonOptions(opts =>
{
    opts.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    opts.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var ssoAuthority = Environment.GetEnvironmentVariable("SSO_AUTHORITY") ?? "https://minisso-pw2f.onrender.com";
var ssoClientSecret = Environment.GetEnvironmentVariable("SSO_CLIENT_SECRET") ?? string.Empty;

static string? ExtractBearerOrSsoCookieToken(HttpContext ctx)
{
    var authHeader = ctx.Request.Headers.Authorization.ToString();
    if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        return authHeader["Bearer ".Length..].Trim();
    }
    if (ctx.Request.Cookies.TryGetValue("vc_access_token", out var ssoCookie) && !string.IsNullOrWhiteSpace(ssoCookie))
    {
        return ssoCookie.Trim();
    }
    return null;
}

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = "MultiJwt";
    options.DefaultChallengeScheme = "MultiJwt";
})
.AddPolicyScheme("MultiJwt", "MiniSSO OIDC JWT or CopilotHub Local Session", options =>
{
    options.ForwardDefaultSelector = ctx =>
    {
        var hubAuth = ctx.RequestServices.GetRequiredService<HubAuthService>();
        if (hubAuth.IsDemoHeaderAuthEnabled &&
            !string.IsNullOrWhiteSpace(ctx.Request.Headers[HubAuthService.DemoUserHeader].FirstOrDefault()))
        {
            return "HubLocal";
        }
        var bearerOrSso = ExtractBearerOrSsoCookieToken(ctx);
        if (!string.IsNullOrWhiteSpace(bearerOrSso))
        {
            if (bearerOrSso.StartsWith(McpTokenService.TokenHeaderPrefix, StringComparison.OrdinalIgnoreCase) ||
                ctx.Request.Path.StartsWithSegments("/mcp") ||
                ctx.Request.Path.StartsWithSegments("/api/v1/mcp"))
            {
                return "HubLocal";
            }
            return HubAuthService.IsLocalHmacTokenFormat(bearerOrSso) ? "HubLocal" : "MiniSsoJwt";
        }
        if (ctx.Request.Cookies.TryGetValue(HubAuthService.CookieName, out var localCookie) &&
            !string.IsNullOrWhiteSpace(localCookie))
        {
            return "HubLocal";
        }
        return "MiniSsoJwt";
    };
})
.AddScheme<AuthenticationSchemeOptions, HubLocalAuthHandler>("HubLocal", _ => { })
.AddJwtBearer("MiniSsoJwt", o =>
{
    o.Authority = ssoAuthority;
    o.RequireHttpsMetadata = ssoAuthority.StartsWith("https", StringComparison.OrdinalIgnoreCase);
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = ssoAuthority,
        ValidateAudience = false,
        ValidateLifetime = true,
        NameClaimType = "name",
        RoleClaimType = "role"
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            ctx.Token ??= ExtractBearerOrSsoCookieToken(ctx.HttpContext);
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddSingleton<IAuthorizationHandler, McpTokenAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, McpAuthorizationMiddlewareResultHandler>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("McpTokenAccess", policy => policy.AddRequirements(new McpTokenRequirement()));
    // SEC-05 Global FallbackPolicy: mặc định yêu cầu xác thực cho mọi /api/* chưa gắn [AllowAnonymous]/[Authorize]
    // (giữ nguyên các endpoint công khai /healthz, /sso-*, /api/auth/*, /api/v1/consent/*, /api/v1/copilot/*, /mcp/* và SPA).
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAssertion(ctx =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true) return true;
            var http = ctx.Resource as HttpContext
                ?? (ctx.Resource as Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext)?.HttpContext;
            if (http is null) return false;
            var p = http.Request.Path;
            if (!p.StartsWithSegments("/api")) return true;
            return p.StartsWithSegments("/api/auth")
                || p.StartsWithSegments("/api/v1/auth")
                || p.StartsWithSegments("/api/v1/consent")
                || p.StartsWithSegments("/api/v1/copilot")
                || p.StartsWithSegments("/api/v1/mcp");
        })
        .Build();
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Register 6 Actionable Governance Copilot Tools
builder.Services.AddSingleton<IVinaCopilotTool, LookupApiCitationsTool>();
builder.Services.AddSingleton<IVinaCopilotTool, QueryUserBehaviorTool>();
builder.Services.AddSingleton<IVinaCopilotTool, AssignUserRoleViaCopilotTool>();
builder.Services.AddSingleton<IVinaCopilotTool, GrantOrDenyApiRuleTool>();
builder.Services.AddSingleton<IVinaCopilotTool, SuspendUserChatbotAccessTool>();
builder.Services.AddSingleton<IVinaCopilotTool, CallRegisteredAppApiTool>();

builder.Services.AddVinaCorePlatform(opts =>
{
    opts.ConnectionString = initialConnStr;
    opts.SystemCode = "MiniCopilotHub";
    opts.RequireConsentRecordForHistory = false;
    opts.Persona = new VinaCopilotPersona(
        BotName: "CopilotHubGovernor",
        SystemCode: "MiniCopilotHub",
        RoleTitle: "Trung tâm Quản trị AI Copilot · Kho Khóa · Trích dẫn API · RBAC · Giám sát Hành vi (39 App)",
        WelcomeMessage: "Xin chào! Tôi là CopilotHubGovernor — trợ lý quản trị AI Copilot toàn hệ sinh thái 39 ứng dụng VinaCore. Bạn có thể tra cứu trích dẫn hàm API, giám sát cảnh báo hành vi bất thường, phân quyền tài khoản hoặc khóa tài khoản vi phạm (luôn xác nhận 2 bước trước khi ghi DB).",
        SuggestedPrompts:
        [
            "Tra cứu trích dẫn API bảng lương trên MiniHR",
            "Giám sát hành vi người dùng và cảnh báo bất thường đang mở",
            "Phân quyền Manager trên MiniDMS cho staff@vinacore.vn",
            "Chặn API /api/v1/hr/payroll/* đối với Staff",
            "Khóa quyền chatbot của intern.probe@vinacore.vn"
        ],
        SystemInstruction: "Luôn trích dẫn tác dụng FunctionCitation trước khi gọi API, không bao giờ tiết lộ API key gốc trong Vault, bắt buộc Thẻ Xác Nhận 2 bước cho mọi thao tác phân quyền hoặc khóa tài khoản.");
    opts.ResolveActor = http => http.RequestServices.GetRequiredService<HubAuthService>().ResolveCopilotActor(http);
});

var app = builder.Build();
var runtimeConnStr = ResolveConn(app.Configuration);
app.Services.GetRequiredService<VinaCoreOptions>().ConnectionString = runtimeConnStr;

app.UseForwardedHeaders();

// Non-blocking background seed on PostgreSQL so /healthz responds 200 OK instantaneously; synchronous on SQLite
var hubStore = app.Services.GetRequiredService<CopilotHubStore>();
var seedCoordinator = app.Services.GetRequiredService<VinaSeedCoordinator>();
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MiniCopilotHub.Startup");

if (VinaDbUtil.IsPostgreSql(runtimeConnStr))
{
    seedCoordinator.StartBackgroundSeed(ct => hubStore.EnsureSchemaAndSeedAsync(ct), startupLogger, 3, lifetime.ApplicationStopping);
}
else
{
    await hubStore.EnsureSchemaAndSeedAsync();
}

app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.Redirect("/" + ctx.Request.QueryString.Value, permanent: true);
        return;
    }
    if (HttpMethods.IsPost(ctx.Request.Method) &&
        ctx.Request.Path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase))
    {
        ctx.RequestServices.GetRequiredService<HubAuthService>().ClearCookie(ctx);
    }
    if (VinaDbUtil.IsPostgreSql(runtimeConnStr) &&
        (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/mcp")) &&
        !ctx.Request.Path.StartsWithSegments("/api/auth"))
    {
        await seedCoordinator.WaitForCurrentSeedAsync(ctx.RequestAborted);
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

// Enforce immediate chatbot suspension gate before VinaCopilotEndpoints executes
app.Use(async (ctx, next) =>
{
    if (HttpMethods.IsPost(ctx.Request.Method) &&
        (ctx.Request.Path.StartsWithSegments("/api/v1/copilot/chat") ||
         ctx.Request.Path.StartsWithSegments("/api/v1/copilot/confirm")))
    {
        var authSvc = ctx.RequestServices.GetRequiredService<HubAuthService>();
        var actor = authSvc.ResolveCopilotActor(ctx);
        if (!string.IsNullOrWhiteSpace(actor.Email))
        {
            var store = ctx.RequestServices.GetRequiredService<CopilotHubStore>();
            var acc = await store.GetAccountAsync(actor.Email, ctx.RequestAborted);
            if (acc?.IsChatbotSuspended == true)
            {
                var mon = ctx.RequestServices.GetRequiredService<BehaviorMonitorService>();
                await mon.IngestEventAsync(new IngestBehaviorEventRequest(
                    UserEmail: actor.Email,
                    UserRoles: string.Join(",", actor.Roles),
                    TenantId: actor.TenantId,
                    AppCode: "MiniCopilotHub",
                    PromptText: "[BLOCKED] Suspended user attempted Copilot access",
                    TargetApi: ctx.Request.Path.Value,
                    HttpMethod: ctx.Request.Method,
                    Outcome: "BlockedByRbac",
                    RiskScore: 90,
                    AnomalyTag: "SUSPENDED_USER_ATTEMPT",
                    LatencyMs: 2,
                    IpAddress: actor.IpAddress), actor.IpAddress, ctx.RequestAborted);

                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    error = "CHATBOT_ACCESS_SUSPENDED",
                    blockedByRbac = true,
                    reply = $"Quyền sử dụng Chatbot của tài khoản '{actor.Email}' đang bị đình chỉ: {acc.SuspendReason ?? "Vi phạm chính sách bảo mật"}."
                }, ctx.RequestAborted);
                return;
            }
        }
    }
    await next();
});

app.MapGet("/healthz", (VinaSeedCoordinator seed) =>
    Results.Ok(new
    {
        status = "ok",
        service = "MiniCopilotHub",
        dotnet = Environment.Version.ToString(),
        seedState = seed.State.ToString(),
        timestampUtc = DateTimeOffset.UtcNow
    })).AllowAnonymous();

// Centralized MiniSSO OAuth2/OIDC endpoints (/api/auth/sso/login, /auth/callback, /api/auth/session, /api/auth/logout)
app.MapVinaSsoAuthEndpoints(o =>
{
    o.Authority = ssoAuthority;
    o.LegacyPasswordClientSecret = ssoClientSecret;
    o.EnableLegacyPasswordLoginApi = false;
});

static async Task<IResult> HandleLocalConsentAuthAsync(
    HttpContext http,
    HubLoginRequest req,
    HubAuthService auth,
    VinaConsentStore consentStore,
    CancellationToken ct)
{
    var check = VinaConsentValidator.ValidateRegistration(req.ConsentProfileAndLogin, req.Email, req.FullName);
    if (!check.IsValid)
    {
        return Results.BadRequest(new { error = check.ErrorCode, message = check.Message });
    }

    var requestedRole = auth.NormalizeRole(req.Role);
    var fullName = req.FullName.Trim();
    string role;
    if (!string.IsNullOrWhiteSpace(req.Password))
    {
        var admin = auth.AuthenticateGlobalAdmin(req.Email, req.Password);
        if (admin is null)
        {
            return Results.Json(new { error = "INVALID_CREDENTIALS", message = "Email hoặc mật khẩu quản trị không đúng." }, statusCode: StatusCodes.Status401Unauthorized);
        }
        role = admin.Role;
        if (string.IsNullOrWhiteSpace(fullName)) fullName = admin.FullName;
    }
    else
    {
        var requestedRoles = requestedRole.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (requestedRoles.Any(r =>
            r.Equals("Admin", StringComparison.OrdinalIgnoreCase) ||
            r.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
            r.Equals("Manager", StringComparison.OrdinalIgnoreCase) ||
            r.Equals("Auditor", StringComparison.OrdinalIgnoreCase)))
        {
            return Results.Json(
                new { error = "CREDENTIALS_REQUIRED", message = "Vai trò quản trị yêu cầu xác thực bằng mật khẩu hợp lệ." },
                statusCode: StatusCodes.Status401Unauthorized);
        }
        role = requestedRole;
    }

    var normalizedEmail = req.Email.Trim().ToLowerInvariant();
    var ip = HubAuthService.ExtractClientIp(http);
    var ua = http.Request.Headers.UserAgent.ToString();

    await consentStore.AcceptAsync(
        new AcceptConsentRequest(
            UserId: normalizedEmail,
            Email: normalizedEmail,
            FullName: fullName,
            Phone: req.Phone,
            Role: role,
            SystemCode: "MiniCopilotHub",
            ConsentProfileAndLogin: req.ConsentProfileAndLogin,
            ConsentPreferencesAndAiHistory: req.ConsentPreferencesAndAiHistory),
        ip,
        ua,
        ct);

    var token = auth.IssueToken(normalizedEmail, normalizedEmail, fullName, role, true, req.ConsentPreferencesAndAiHistory);
    auth.AttachCookie(http, token);

    return Results.Ok(new
    {
        accessToken = token,
        session = new HubSessionInfo(
            Authenticated: true,
            UserId: normalizedEmail,
            Email: normalizedEmail,
            FullName: fullName,
            Roles: role.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            ConsentTier1: true,
            ConsentTier2: req.ConsentPreferencesAndAiHistory,
            PolicyVersion: VinaConsentPolicy.Default.PolicyVersion,
            Tenant: "VINACORE")
    });
}

app.MapPost("/api/auth/login", HandleLocalConsentAuthAsync).AllowAnonymous();
app.MapPost("/api/auth/register", HandleLocalConsentAuthAsync).AllowAnonymous();

app.MapControllers();

// VinaCore Platform Consent (ND 13/2023) & Actionable Copilot Endpoints
app.UseVinaCorePlatform("/api/v1/consent", "/api/v1/copilot");

// SPA Fallback for client-side React Router routes
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();

public partial class Program;
