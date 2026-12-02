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
    /// Valida los access tokens de G1 (firma con JWKS, emisor, audiencia y caducidad) como esquema por defecto
    /// <see cref="JwtBearerDefaults.AuthenticationScheme"/>, sin renombrar claims (<c>sub</c>, <c>roles</c>, <c>permissions</c>).
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configuration">Configuración que contiene la sección <paramref name="sectionName"/>.</param>
    /// <param name="sectionName">Nombre de la sección; por defecto, <c>G1Identity</c>.</param>
    /// <returns>El builder de autenticación para añadir más esquemas.</returns>
    /// <exception cref="InvalidOperationException">Falta <c>Authority</c> o <c>Audience</c>.</exception>
    public static AuthenticationBuilder AddG1Authentication(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = G1IdentityOptions.DefaultSectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return services.AddG1Authentication(options => configuration.GetSection(sectionName).Bind(options));
    }

    /// <summary>
    /// Valida los access tokens de G1 como esquema por defecto, con configuración por código.
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configure">Configura <see cref="G1IdentityOptions"/>.</param>
    /// <returns>El builder de autenticación para añadir más esquemas.</returns>
    /// <exception cref="InvalidOperationException">Falta <c>Authority</c> o <c>Audience</c>.</exception>
    public static AuthenticationBuilder AddG1Authentication(this IServiceCollection services, Action<G1IdentityOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new G1IdentityOptions();
        configure(options);
        options.Validate();

        services.AddAuthorization();

        return services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, jwt =>
            {
                jwt.Authority = options.Authority!.ToString().TrimEnd('/');
                jwt.RequireHttpsMetadata = options.RequireHttpsMetadata;
                jwt.MapInboundClaims = false;
                jwt.BackchannelHttpHandler = options.BackchannelHttpHandler;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = options.Authority.ToString().TrimEnd('/'),
                    ValidAudiences = options.GetValidAudiences().ToList(),
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = options.ClockSkew,
                    NameClaimType = G1ClaimTypes.Name,
                    RoleClaimType = G1ClaimTypes.Roles,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                };

                if (options.WriteProblemDetails)
                {
                    jwt.Events = new JwtBearerEvents
                    {
                        OnChallenge = WriteChallengeAsync,
                        OnForbidden = context => G1Problems.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden, G1ErrorCodes.PermissionDenied),
                    };
                }
            });
    }

    /// <summary>
    /// Registra <see cref="IG1IdentityClient"/> apuntando a <c>G1Identity:Authority</c>.
    /// Encadena <see cref="G1IdentityClientBuilderExtensions.ForwardCurrentUserAccessToken"/> para llamar en nombre del usuario.
    /// </summary>
    /// <param name="services">Servicios de la aplicación.</param>
    /// <param name="configuration">Configuración que contiene la sección <paramref name="sectionName"/>.</param>
    /// <param name="sectionName">Nombre de la sección; por defecto, <c>G1Identity</c>.</param>
    /// <returns>El builder del cliente HTTP.</returns>
    /// <exception cref="InvalidOperationException">Falta <c>Authority</c>.</exception>
    public static IHttpClientBuilder AddG1IdentityClient(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = G1IdentityOptions.DefaultSectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var authority = configuration.GetSection(sectionName).GetValue<Uri>(nameof(G1IdentityOptions.Authority))
            ?? throw new InvalidOperationException($"Configura '{sectionName}:Authority' con la URL absoluta del emisor de G1.");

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

    private static Task WriteChallengeAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();

        var hasCredential = context.AuthenticateFailure is not null
            || context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

        context.Response.Headers.WWWAuthenticate = hasCredential ? "Bearer error=\"invalid_token\"" : "Bearer";

        return G1Problems.WriteAsync(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            hasCredential ? G1ErrorCodes.SessionInvalid : G1ErrorCodes.SessionRequired);
    }
}
