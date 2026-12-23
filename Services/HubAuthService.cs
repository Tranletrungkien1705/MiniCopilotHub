using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using MiniCopilotHub.Models;
using VinaCore.Core.Consent;
using VinaCore.Core.Copilot;
using VinaCore.Core.Security;

namespace MiniCopilotHub.Services;

public sealed class HubAuthService
{
    public const string CookieName = "copilothub_auth";
    public const string DemoUserHeader = "X-Demo-User";
    public const string DemoRoleHeader = "X-Demo-Role";

    private static readonly string[] AllowedRoles = ["Guest", "User", "Staff", "Sales", "Dealer", "Auditor", "Manager", "Admin", "SuperAdmin"];

    private static readonly VinaGlobalAdminRoster GlobalAdmins = new([
        new VinaGlobalAdminSeed("kientlt59@mmail.com", "Kien Global Admin", "Admin", "$vc-pbkdf2$100000$dmt3FRiboRNLqInIf3DoQA==$9iK5MFY5fVp5ijxPSMGfmzbCkmu4T6NnndvYyV2fAsY="),
        new VinaGlobalAdminSeed("kientlt59@gmail.com", "Kien Global Admin", "Admin", "$vc-pbkdf2$100000$dmt3FRiboRNLqInIf3DoQA==$9iK5MFY5fVp5ijxPSMGfmzbCkmu4T6NnndvYyV2fAsY="),
        new VinaGlobalAdminSeed("tltkien1705@gmail.com", "Kien TLT Global Admin", "Admin", "$vc-pbkdf2$100000$7f+lIswwrlQSOJ29Z4qb1Q==$F2PooihFUYRrc3FhqMsR3CMWtNHMjmro5KoXe/G3vh4="),
        new VinaGlobalAdminSeed("vun75584@gmail.com", "Vu Global Admin", "Admin", "$vc-pbkdf2$100000$aBaMAZw+zARi86K1UDM4Yg==$qLqtZLSSePYqA6TWGAGtUgmIKKTlfmaZwwY4VpR9W2w=")
    ]);

    private readonly byte[] _hmacKey;
    private readonly bool _enableDemoHeaderAuth;

    public HubAuthService(IConfiguration config, IHostEnvironment env)
    {
        var secret = Environment.GetEnvironmentVariable("COPILOTHUB_AUTH_SECRET")
            ?? config["CopilotHub:AuthSecret"]
            ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); // không có khóa cấu hình thì khóa ngẫu nhiên theo lần chạy, không dùng chuỗi cố định trong mã nguồn
        // v2: phiên ký trước bản này có thể đã cấp không cần mật khẩu, đổi số để mọi phiên cũ hết hiệu lực
        _hmacKey = SHA256.HashData(Encoding.UTF8.GetBytes(secret + "|session-v2"));

        var explicitFlag = Environment.GetEnvironmentVariable("ENABLE_DEMO_HEADER_AUTH")
            ?? config["CopilotHub:EnableDemoHeaderAuth"];
        _enableDemoHeaderAuth = !string.IsNullOrWhiteSpace(explicitFlag)
            ? string.Equals(explicitFlag.Trim(), "true", StringComparison.OrdinalIgnoreCase)
            : env.IsDevelopment();
    }

    public bool IsDemoHeaderAuthEnabled => _enableDemoHeaderAuth;

    public VinaGlobalAdminSeed? AuthenticateGlobalAdmin(string? email, string? password) =>
        GlobalAdmins.Authenticate(email, password);

    public string NormalizeRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return "Staff";
        var parts = role.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var normalized = parts
            .Select(p => AllowedRoles.FirstOrDefault(r => r.Equals(p, StringComparison.OrdinalIgnoreCase)))
            .Where(r => r is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return normalized.Count > 0 ? string.Join(",", normalized) : "Staff";
    }

    public string IssueToken(string userId, string email, string fullName, string role, bool tier1, bool tier2, string tenant = "VINACORE")
    {
        var payload = new SessionTokenPayload(
            UserId: userId,
            Email: email,
            FullName: fullName,
            Role: NormalizeRole(role),
            Tier1: tier1,
            Tier2: tier2,
            Tenant: tenant,
            ExpiresUnix: DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds());

        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        var b64 = Base64UrlEncode(json);
        var sig = Base64UrlEncode(HMACSHA256.HashData(_hmacKey, Encoding.ASCII.GetBytes(b64)));
        return $"{b64}.{sig}";
    }

    public void AttachCookie(HttpContext http, string token)
    {
        http.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = http.Request.IsHttps,
            Expires = DateTimeOffset.UtcNow.AddDays(7),
            Path = "/"
        });
    }

    public void ClearCookie(HttpContext http)
    {
        http.Response.Cookies.Delete(CookieName, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = http.Request.IsHttps,
            Path = "/"
        });
    }

    public ClaimsPrincipal? TryBuildLocalPrincipal(string? token, string schemeName = "HubLocal")
    {
        if (string.IsNullOrWhiteSpace(token) || !TryValidateToken(token, out var payload) || payload is null)
        {
            return null;
        }

        var roles = payload.Role.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var claims = new List<Claim>
        {
            new("sub", payload.UserId),
            new(ClaimTypes.NameIdentifier, payload.UserId),
            new("email", payload.Email),
            new(ClaimTypes.Email, payload.Email),
            new("name", payload.FullName),
            new(ClaimTypes.Name, payload.FullName),
            new("tenant", payload.Tenant ?? "VINACORE"),
            new("tenant_id", payload.Tenant ?? "VINACORE"),
            new("vc_tier1", payload.Tier1 ? "true" : "false"),
            new("vc_tier2", payload.Tier2 ? "true" : "false")
        };

        foreach (var r in roles)
        {
            claims.Add(new Claim("role", r));
            claims.Add(new Claim(ClaimTypes.Role, r));
        }

        var identity = new ClaimsIdentity(claims, schemeName, "name", "role");
        return new ClaimsPrincipal(identity);
    }

    public ClaimsPrincipal? TryBuildDemoHeaderPrincipal(HttpContext http, string schemeName = "HubLocal")
    {
        if (!_enableDemoHeaderAuth)
        {
            return null;
        }

        var demoUser = http.Request.Headers[DemoUserHeader].FirstOrDefault()?.Trim();
        if (string.IsNullOrWhiteSpace(demoUser))
        {
            return null;
        }

        var email = demoUser.Contains('@') ? demoUser.ToLowerInvariant() : $"{demoUser.ToLowerInvariant()}@vinacore.vn";
        var explicitRole = http.Request.Headers[DemoRoleHeader].FirstOrDefault()?.Trim();
        var inferredRole = !string.IsNullOrWhiteSpace(explicitRole)
            ? NormalizeRole(explicitRole)
            : InferDemoRole(email);

        var roles = inferredRole.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var claims = new List<Claim>
        {
            new("sub", email),
            new(ClaimTypes.NameIdentifier, email),
            new("email", email),
            new(ClaimTypes.Email, email),
            new("name", email),
            new(ClaimTypes.Name, email),
            new("tenant", "VINACORE"),
            new("tenant_id", "VINACORE"),
            new("vc_tier1", "true"),
            new("vc_tier2", "true")
        };

        foreach (var r in roles)
        {
            claims.Add(new Claim("role", r));
            claims.Add(new Claim(ClaimTypes.Role, r));
        }

        var identity = new ClaimsIdentity(claims, schemeName, "name", "role");
        return new ClaimsPrincipal(identity);
    }

    private static string InferDemoRole(string email)
    {
        if (email.StartsWith("superadmin", StringComparison.OrdinalIgnoreCase)) return "SuperAdmin,Admin";
        if (email.StartsWith("admin", StringComparison.OrdinalIgnoreCase)) return "Admin";
        if (email.StartsWith("manager", StringComparison.OrdinalIgnoreCase)) return "Manager";
        if (email.StartsWith("auditor", StringComparison.OrdinalIgnoreCase)) return "Auditor,Manager";
        if (email.StartsWith("sales", StringComparison.OrdinalIgnoreCase)) return "Sales";
        if (email.StartsWith("guest", StringComparison.OrdinalIgnoreCase)) return "Guest";
        return "Staff";
    }

    public HubSessionInfo ResolveSession(HttpContext http)
    {
        if (http.User.Identity?.IsAuthenticated == true)
        {
            var uid = http.User.FindFirstValue("sub")
                ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? http.User.FindFirstValue("email")
                ?? http.User.Identity.Name
                ?? "authenticated-user";
            var email = http.User.FindFirstValue("email")
                ?? http.User.FindFirstValue(ClaimTypes.Email)
                ?? (uid.Contains('@') ? uid : $"{uid}@vinacore.vn");
            var name = http.User.FindFirstValue("name")
                ?? http.User.FindFirstValue(ClaimTypes.Name)
                ?? http.User.Identity.Name
                ?? email;
            var tenant = http.User.FindFirstValue("tenant")
                ?? http.User.FindFirstValue("tenant_id")
                ?? "VINACORE";
            var roles = http.User.FindAll(ClaimTypes.Role)
                .Concat(http.User.FindAll("role"))
                .Concat(http.User.FindAll("roles"))
                .SelectMany(c => c.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (roles.Count == 0) roles.Add("Staff");

            var tier1 = !string.Equals(http.User.FindFirstValue("vc_tier1"), "false", StringComparison.OrdinalIgnoreCase);
            var tier2 = !string.Equals(http.User.FindFirstValue("vc_tier2"), "false", StringComparison.OrdinalIgnoreCase);

            return new HubSessionInfo(true, uid, email, name, roles, tier1, tier2, VinaConsentPolicy.Default.PolicyVersion, tenant);
        }

        var token = ExtractRawToken(http);
        if (!string.IsNullOrEmpty(token) && TryValidateToken(token, out var payload) && payload is not null)
        {
            var roles = payload.Role.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new HubSessionInfo(
                Authenticated: true,
                UserId: payload.UserId,
                Email: payload.Email,
                FullName: payload.FullName,
                Roles: roles,
                ConsentTier1: payload.Tier1,
                ConsentTier2: payload.Tier2,
                PolicyVersion: VinaConsentPolicy.Default.PolicyVersion,
                Tenant: payload.Tenant ?? "VINACORE");
        }

        return new HubSessionInfo(
            Authenticated: false,
            UserId: "guest",
            Email: string.Empty,
            FullName: "Khách truy cập",
            Roles: ["Guest"],
            ConsentTier1: false,
            ConsentTier2: false,
            PolicyVersion: VinaConsentPolicy.Default.PolicyVersion,
            Tenant: null);
    }

    public CopilotActorContext ResolveCopilotActor(HttpContext http)
    {
        var session = ResolveSession(http);
        var tenantId = http.User.FindFirstValue("tenant_id") ?? http.User.FindFirstValue("tenant") ?? session.Tenant;
        return new CopilotActorContext(
            UserId: session.UserId,
            Email: string.IsNullOrWhiteSpace(session.Email) ? null : session.Email,
            FullName: session.FullName,
            Roles: session.Roles,
            TenantId: tenantId,
            IpAddress: ExtractClientIp(http));
    }

    public static string? ExtractClientIp(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var first = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(first)) return first;
        }
        return http.Connection.RemoteIpAddress?.ToString();
    }

    public static string? ExtractRawToken(HttpContext http)
    {
        var authHeader = http.Request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return authHeader["Bearer ".Length..].Trim();
        }
        return http.Request.Cookies.TryGetValue(CookieName, out var cookieVal) ? cookieVal : null;
    }

    public static bool IsLocalHmacTokenFormat(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        var firstDot = token.IndexOf('.');
        if (firstDot <= 0) return false;
        return token.IndexOf('.', firstDot + 1) < 0;
    }

    private bool TryValidateToken(string token, out SessionTokenPayload? payload)
    {
        payload = null;
        var dot = token.IndexOf('.');
        if (dot <= 0 || dot >= token.Length - 1) return false;

        var b64 = token[..dot];
        var sigB64 = token[(dot + 1)..];
        var expectedSig = Base64UrlEncode(HMACSHA256.HashData(_hmacKey, Encoding.ASCII.GetBytes(b64)));

        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(sigB64), Encoding.ASCII.GetBytes(expectedSig)))
        {
            return false;
        }

        try
        {
            var jsonBytes = Base64UrlDecode(b64);
            var parsed = JsonSerializer.Deserialize<SessionTokenPayload>(jsonBytes);
            if (parsed is null || parsed.ExpiresUnix < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                return false;
            }
            payload = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }

    private sealed record SessionTokenPayload(
        string UserId,
        string Email,
        string FullName,
        string Role,
        bool Tier1,
        bool Tier2,
        string? Tenant,
        long ExpiresUnix);
}

public sealed class HubLocalAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    HubAuthService authService) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var demoPrincipal = authService.TryBuildDemoHeaderPrincipal(Context, Scheme.Name);
        if (demoPrincipal is not null)
        {
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(demoPrincipal, Scheme.Name)));
        }

        var token = HubAuthService.ExtractRawToken(Context);
        if (string.IsNullOrWhiteSpace(token) || !HubAuthService.IsLocalHmacTokenFormat(token))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var principal = authService.TryBuildLocalPrincipal(token, Scheme.Name);
        if (principal is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid CopilotHub session token."));
        }

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
