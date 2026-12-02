using System.Security.Claims;
using G1.Identity.Client;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.Mock.Security;

/// <summary>
/// Esquemas de autenticación del mock: cookie de sesión de persona y Bearer, combinados en un esquema por defecto.
/// </summary>
internal static class MockAuthentication
{
    public const string DefaultScheme = "G1";
    public const string CookieScheme = "G1Session";
    public const string BearerScheme = JwtBearerDefaults.AuthenticationScheme;
    public const string CookieName = "__Host-g1.session";

    public static IServiceCollection AddMockAuthentication(this IServiceCollection services, MockOptions options)
    {
        services
            .AddAuthentication(DefaultScheme)
            .AddPolicyScheme(DefaultScheme, "Cookie o Bearer", policy =>
            {
                policy.ForwardDefaultSelector = context =>
                    context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                        ? BearerScheme
                        : CookieScheme;
            })
            .AddCookie(CookieScheme, cookie =>
            {
                cookie.Cookie.Name = CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.Path = "/";
                cookie.ExpireTimeSpan = options.Lifetimes.SessionAbsolute;
                cookie.SlidingExpiration = false;
                cookie.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = ValidateCookieSessionAsync,
                    OnRedirectToLogin = context => WriteUnauthorizedAsync(context.HttpContext),
                    OnRedirectToAccessDenied = context => WriteForbiddenAsync(context.HttpContext),
                };
            })
            .AddJwtBearer(BearerScheme, jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = ValidateBearerSession,
                    OnChallenge = context =>
                    {
                        context.HandleResponse();
                        return WriteUnauthorizedAsync(context.HttpContext);
                    },
                    OnForbidden = context => WriteForbiddenAsync(context.HttpContext),
                };
            });

        // La clave se resuelve del contenedor para no duplicar la clave efímera.
        services.AddOptions<JwtBearerOptions>(BearerScheme).Configure<SigningKeys>((jwt, keys) =>
        {
            jwt.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = options.Issuer,
                ValidAudience = G1Audiences.IdentityApi,
                IssuerSigningKey = keys.ValidationKey,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = options.Lifetimes.ClockSkew,
                NameClaimType = G1ClaimTypes.Name,
                RoleClaimType = G1ClaimTypes.Roles,
                RequireExpirationTime = true,
            };
        });

        services.AddAuthorization();
        return services;
    }

    public static ClaimsPrincipal CreateCookiePrincipal(MockPersona persona, MockSession session)
    {
        List<Claim> claims =
        [
            new(G1ClaimTypes.Subject, persona.UserId),
            new(G1ClaimTypes.SessionId, session.SessionId),
            new(G1ClaimTypes.Name, persona.DisplayName),
            new(G1ClaimTypes.ClientId, session.ClientId),
            .. persona.Roles.Select(role => new Claim(G1ClaimTypes.Roles, role)),
            .. persona.Permissions.Select(permission => new Claim(G1ClaimTypes.Permissions, permission)),
        ];

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme, G1ClaimTypes.Name, G1ClaimTypes.Roles));
    }

    public static bool IsCookieAuthenticated(HttpContext context) =>
        context.User.Identity?.AuthenticationType == CookieScheme;

    private static Task ValidateCookieSessionAsync(CookieValidatePrincipalContext context)
    {
        var store = context.HttpContext.RequestServices.GetRequiredService<MockStore>();
        var principal = context.Principal;
        if (store.TouchActiveSession(principal?.GetG1SessionId(), principal?.GetG1UserId()) is null)
        {
            context.RejectPrincipal();
            context.HttpContext.Items[InvalidCredentialKey] = true;
        }

        return Task.CompletedTask;
    }

    private static Task ValidateBearerSession(TokenValidatedContext context)
    {
        var store = context.HttpContext.RequestServices.GetRequiredService<MockStore>();
        var principal = context.Principal;
        var tokenId = principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;

        if (store.IsAccessTokenRevoked(tokenId) || store.TouchActiveSession(principal?.GetG1SessionId(), principal?.GetG1UserId()) is null)
        {
            context.Fail("La sesión del token no está activa.");
        }

        return Task.CompletedTask;
    }

    private const string InvalidCredentialKey = "g1.invalid-credential";

    private static Task WriteUnauthorizedAsync(HttpContext context)
    {
        var hasBearer = context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        var hasCredential = hasBearer || context.Items.ContainsKey(InvalidCredentialKey) || context.Request.Cookies.ContainsKey(CookieName);

        if (hasBearer || !hasCredential)
        {
            context.Response.Headers.WWWAuthenticate = hasCredential ? "Bearer error=\"invalid_token\"" : "Bearer";
        }

        return G1Problems.WriteAsync(
            context,
            StatusCodes.Status401Unauthorized,
            hasCredential ? G1ErrorCodes.SessionInvalid : G1ErrorCodes.SessionRequired);
    }

    private static Task WriteForbiddenAsync(HttpContext context) =>
        G1Problems.WriteAsync(context, StatusCodes.Status403Forbidden, G1ErrorCodes.PermissionDenied);
}

/// <summary>
/// Inicia y cierra la sesión de persona del mock.
/// </summary>
internal static class PersonaSignIn
{
    public static async Task<MockSession> SignInAsync(HttpContext context, MockPersona persona, string clientId)
    {
        var store = context.RequestServices.GetRequiredService<MockStore>();
        var session = store.CreateSession(persona.UserId, clientId, DeviceLabels.FromUserAgent(context.Request.Headers.UserAgent.ToString()));

        await context.SignInAsync(MockAuthentication.CookieScheme, MockAuthentication.CreateCookiePrincipal(persona, session));
        context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("G1.Identity.Mock.Audit")
            .LogInformation("Auditoría: autenticación de {UserId} en la sesión {SessionId}.", persona.UserId, session.SessionId);

        return session;
    }
}

/// <summary>
/// Etiqueta legible del dispositivo a partir del user agent, sin IP ni datos identificativos.
/// </summary>
internal static class DeviceLabels
{
    public static string FromUserAgent(string userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Cliente de desarrollo";
        }

        var browser = userAgent switch
        {
            _ when userAgent.Contains("Edg/", StringComparison.Ordinal) => "Edge",
            _ when userAgent.Contains("Firefox/", StringComparison.Ordinal) => "Firefox",
            _ when userAgent.Contains("Chrome/", StringComparison.Ordinal) => "Chrome",
            _ when userAgent.Contains("Safari/", StringComparison.Ordinal) => "Safari",
            _ when userAgent.StartsWith("curl/", StringComparison.OrdinalIgnoreCase) => "curl",
            _ when userAgent.Contains("PowerShell", StringComparison.OrdinalIgnoreCase) => "PowerShell",
            _ => "Cliente de desarrollo",
        };

        var system = userAgent switch
        {
            _ when userAgent.Contains("Windows", StringComparison.Ordinal) => " en Windows",
            _ when userAgent.Contains("Android", StringComparison.Ordinal) => " en Android",
            _ when userAgent.Contains("iPhone", StringComparison.Ordinal) || userAgent.Contains("iPad", StringComparison.Ordinal) => " en iOS",
            _ when userAgent.Contains("Mac OS", StringComparison.Ordinal) => " en macOS",
            _ when userAgent.Contains("Linux", StringComparison.Ordinal) => " en Linux",
            _ => string.Empty,
        };

        return browser + system;
    }
}
