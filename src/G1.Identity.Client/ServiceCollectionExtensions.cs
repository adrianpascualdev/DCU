using G1.Identity.Client;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registro de la autenticación y del cliente de G1 en la API de un módulo consumidor.
/// </summary>
public static class G1IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Valida los access tokens de G1 como esquema por defecto <see cref="JwtBearerDefaults.AuthenticationScheme"/>:
    /// firma RS256 con JWKS, <c>iss</c>, <c>aud</c> exacta, <c>exp</c>, <c>nbf</c> y el scope de la audiencia.
    /// No renombra claims (<c>sub</c>, <c>roles</c>, <c>permissions</c>).
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configuration">Configuración que contiene la sección <paramref name="sectionName"/>.</param>
    /// <param name="sectionName">Nombre de la sección; por defecto, <c>Identity</c>.</param>
    /// <returns>El builder de autenticación para añadir más esquemas.</returns>
    /// <exception cref="InvalidOperationException">Falta el emisor o la audiencia.</exception>
    public static AuthenticationBuilder AddG1Authentication(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = G1IdentityOptions.DefaultSectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return services.AddG1Authentication(options => Bind(configuration, sectionName, options));
    }

    /// <summary>
    /// Valida los access tokens de G1 como esquema por defecto, con configuración por código.
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configure">Configura <see cref="G1IdentityOptions"/>.</param>
    /// <returns>El builder de autenticación para añadir más esquemas.</returns>
    /// <exception cref="InvalidOperationException">Falta el emisor o la audiencia.</exception>
    public static AuthenticationBuilder AddG1Authentication(this IServiceCollection services, Action<G1IdentityOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new G1IdentityOptions();
        configure(options);
        options.Validate();

        var issuer = options.Authority!.ToString().TrimEnd('/');
        var requiredScope = options.EffectiveRequiredScope;

        services.AddAuthorization();

        return services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, jwt =>
            {
                jwt.Authority = issuer;
                jwt.RequireHttpsMetadata = options.RequireHttpsMetadata;
                jwt.MapInboundClaims = false;
                jwt.BackchannelHttpHandler = options.BackchannelHttpHandler;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = issuer,
                    ValidAudience = options.Audience,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = options.ClockSkew,
                    NameClaimType = G1ClaimTypes.Name,
                    RoleClaimType = G1ClaimTypes.Roles,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidateLifetime = true,
                };

                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        if (requiredScope is not null && !HasScope(context.Principal, requiredScope))
                        {
                            context.Fail($"El token no incluye el scope {requiredScope}.");
                        }

                        return Task.CompletedTask;
                    },
                };

                if (options.WriteProblemDetails)
                {
                    jwt.Events.OnChallenge = WriteChallengeAsync;
                    jwt.Events.OnForbidden = context => G1Problems.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden, G1ErrorCodes.Forbidden);
                }
            });
    }

    /// <summary>
    /// Registra <see cref="IG1IdentityClient"/> apuntando al emisor de G1. Encadena
    /// <see cref="G1IdentityClientBuilderExtensions.UseG1ServiceCredentials"/> para llamadas de servicio
    /// (verificación, contactos) o <see cref="G1IdentityClientBuilderExtensions.ForwardCurrentUserAccessToken"/>
    /// para llamadas en nombre del usuario (delegaciones).
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configuration">Configuración que contiene la sección <paramref name="sectionName"/>.</param>
    /// <param name="sectionName">Nombre de la sección; por defecto, <c>Identity</c>.</param>
    /// <returns>El builder del cliente HTTP.</returns>
    /// <exception cref="InvalidOperationException">Falta el emisor.</exception>
    public static IHttpClientBuilder AddG1IdentityClient(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = G1IdentityOptions.DefaultSectionName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new G1IdentityOptions();
        Bind(configuration, sectionName, options);
        var authority = options.Authority
            ?? throw new InvalidOperationException(
                $"Configura '{sectionName}:Authority' u '{G1IdentityOptions.AuthorityEnvironmentKey}' con la URL absoluta del emisor de G1.");

        services.AddG1ServiceTokens(configuration, sectionName);
        return services.AddG1IdentityClient(authority);
    }

    /// <summary>Registra <see cref="IG1IdentityClient"/> apuntando a la URL indicada.</summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="authority">URL del emisor de G1.</param>
    /// <returns>El builder del cliente HTTP.</returns>
    public static IHttpClientBuilder AddG1IdentityClient(this IServiceCollection services, Uri authority)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(authority);

        var baseAddress = new Uri(authority.ToString().TrimEnd('/') + "/");
        return services.AddHttpClient<IG1IdentityClient, G1IdentityClient>(client => client.BaseAddress = baseAddress);
    }

    /// <summary>
    /// Registra la obtención y caché de tokens de servicio (Client Credentials) con
    /// <c>Identity:Authority</c>, <c>Identity:ServiceClient:ClientId</c> e <c>Identity:ServiceClient:ClientSecret</c>.
    /// Úsalo con <see cref="G1IdentityClientBuilderExtensions.UseG1ServiceCredentials"/> en los clientes HTTP hacia G2 o G3.
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configuration">Configuración.</param>
    /// <param name="sectionName">Nombre de la sección; por defecto, <c>Identity</c>.</param>
    /// <returns>Los mismos servicios.</returns>
    public static IServiceCollection AddG1ServiceTokens(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = G1IdentityOptions.DefaultSectionName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<G1IdentityOptions>().Configure(options => Bind(configuration, sectionName, options));
        services.AddHttpClient(G1ServiceTokenProvider.HttpClientName);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<G1ServiceTokenProvider>();
        return services;
    }

    private static void Bind(IConfiguration configuration, string sectionName, G1IdentityOptions options)
    {
        configuration.GetSection(sectionName).Bind(options);
        if (options.Authority is null && Uri.TryCreate(configuration[G1IdentityOptions.AuthorityEnvironmentKey], UriKind.Absolute, out var authority))
        {
            options.Authority = authority;
        }
    }

    private static bool HasScope(System.Security.Claims.ClaimsPrincipal? principal, string scope) =>
        principal?.FindAll(G1ClaimTypes.Scope)
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal) == true;

    private static Task WriteChallengeAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();

        var hasCredential = context.AuthenticateFailure is not null
            || context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

        context.Response.Headers.WWWAuthenticate = hasCredential ? "Bearer error=\"invalid_token\"" : "Bearer";
        return G1Problems.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized, G1ErrorCodes.Unauthenticated);
    }
}
