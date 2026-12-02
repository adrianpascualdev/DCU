using System.Security.Claims;
using G1.Identity.Client;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.Mock.Security;

/// <summary>
/// Esquemas de autenticación del mock. La API de identidad solo acepta Bearer con audiencia <c>identity-api</c> y scope
/// <c>identity.api</c>; la cookie de sesión solo se usa en <c>/connect/authorize</c> y <c>/connect/logout</c>.
/// </summary>
internal static class MockAuthentication
{
    public const string CookieScheme = "G1Session";
    public const string BearerScheme = JwtBearerDefaults.AuthenticationScheme;
    public const string UserInfoScheme = "G1UserInfo";
    public const string CookieName = "__Host-g1.session";

    /// <summary>Política para endpoints que actúan sobre la persona autenticada (no admiten tokens de servicio).</summary>
    public const string UserPolicy = "g1-user";

    public static IServiceCollection AddMockAuthentication(this IServiceCollection services, MockOptions options)
    {
        services
            .AddAuthentication(BearerScheme)
            .AddCookie(CookieScheme, cookie =>
            {
                cookie.Cookie.Name = CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.Path = "/";
                cookie.ExpireTimeSpan = options.Lifetimes.SessionAbsolute;
                cookie.SlidingExpiration = false;
                cookie.Events = new CookieAuthenticationEvents { OnValidatePrincipal = ValidateCookieSessionAsync };
            })
            .AddJwtBearer(BearerScheme, jwt => ConfigureEvents(jwt, requireIdentityScope: true))
            .AddJwtBearer(UserInfoScheme, jwt => ConfigureEvents(jwt, requireIdentityScope: false));

        // La clave se resuelve del contenedor para no duplicar la clave efímera.
        services.AddOptions<JwtBearerOptions>(BearerScheme).Configure<SigningKeys>((jwt, keys) =>
            jwt.TokenValidationParameters = CreateValidationParameters(options, keys, G1Audiences.IdentityApi));
        services.AddOptions<JwtBearerOptions>(UserInfoScheme).Configure<SigningKeys>((jwt, keys) =>
            jwt.TokenValidationParameters = CreateValidationParameters(options, keys, audience: null));

        services.AddAuthorizationBuilder()
            .AddPolicy(UserPolicy, policy => policy.RequireAuthenticatedUser().RequireClaim(G1ClaimTypes.SessionId));

        return services;
    }

    private static void ConfigureEvents(JwtBearerOptions jwt, bool requireIdentityScope)
    {
        jwt.MapInboundClaims = false;
        jwt.Events = new JwtBearerEvents
        {
            OnTokenValidated = context => ValidateBearerToken(context, requireIdentityScope),
            OnChallenge = context =>
            {
                context.HandleResponse();
                return WriteUnauthorizedAsync(context.HttpContext);
            },
            OnForbidden = context => G1Problems.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden, G1ErrorCodes.Forbidden),
        };
    }

    private static TokenValidationParameters CreateValidationParameters(MockOptions options, SigningKeys keys, string? audience) => new()
    {
        ValidIssuer = options.Issuer,
        ValidateAudience = audience is not null,
        ValidAudience = audience,
        IssuerSigningKey = keys.ValidationKey,
        ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
        ClockSkew = options.Lifetimes.ClockSkew,
        NameClaimType = G1ClaimTypes.Name,
        RoleClaimType = G1ClaimTypes.Roles,
        RequireExpirationTime = true,
    };

    public static ClaimsPrincipal CreateCookiePrincipal(MockPersona persona, MockSession session)
    {
        List<Claim> claims =
        [
            new(G1ClaimTypes.Subject, persona.UserId),
            new(G1ClaimTypes.SessionId, session.SessionId),
            new(G1ClaimTypes.Name, persona.DisplayName),
            new(G1ClaimTypes.ClientId, session.ClientId),
        ];

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme, G1ClaimTypes.Name, G1ClaimTypes.Roles));
    }

    private static Task ValidateCookieSessionAsync(CookieValidatePrincipalContext context)
    {
        var store = context.HttpContext.RequestServices.GetRequiredService<MockStore>();
        var principal = context.Principal;
        if (store.TouchActiveSession(principal?.GetG1SessionId(), principal?.GetG1UserId()) is null)
        {
            context.RejectPrincipal();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Un token de usuario exige una sesión activa; uno de servicio, un cliente confidencial registrado. En la API de
    /// identidad, además, el scope <c>identity.api</c>.
    /// </summary>
    private static Task ValidateBearerToken(TokenValidatedContext context, bool requireIdentityScope)
    {
        var services = context.HttpContext.RequestServices;
        var store = services.GetRequiredService<MockStore>();
        var principal = context.Principal!;
        var tokenId = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        var sessionId = principal.GetG1SessionId();

        bool valid;
        if (store.IsAccessTokenRevoked(tokenId))
        {
            valid = false;
        }
        else if (sessionId is not null)
        {
            valid = store.TouchActiveSession(sessionId, principal.GetG1UserId()) is not null;
        }
        else
        {
            var clientId = principal.FindFirst(G1ClaimTypes.ClientId)?.Value;
            var options = services.GetRequiredService<IOptions<MockOptions>>().Value;
            valid = clientId is not null
                && clientId == principal.GetG1UserId()
                && options.Clients.Any(client => client.ClientId == clientId && client.Type == MockClientType.Confidential);
        }

        if (valid && requireIdentityScope)
        {
            valid = (principal.FindFirst(G1ClaimTypes.Scope)?.Value ?? string.Empty)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains(G1Scopes.IdentityApi, StringComparer.Ordinal);
        }

        if (!valid)
        {
            context.Fail("El token no está activo o no es válido para este recurso.");
        }

        return Task.CompletedTask;
    }

    private static Task WriteUnauthorizedAsync(HttpContext context)
    {
        var hasBearer = context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        context.Response.Headers.WWWAuthenticate = hasBearer ? "Bearer error=\"invalid_token\"" : "Bearer";
        return G1Problems.WriteAsync(context, StatusCodes.Status401Unauthorized, G1ErrorCodes.Unauthenticated);
    }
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
