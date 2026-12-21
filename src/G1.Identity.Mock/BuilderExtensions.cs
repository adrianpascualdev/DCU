using System.Threading.RateLimiting;
using G1.Identity.Mock;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Accounts;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Exceptions;
using G1.Identity.Mock.Hosting;
using G1.Identity.Mock.OpenApi;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Resources;
using G1.Identity.Mock.Services;
using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using HeaderNames = Microsoft.Net.Http.Headers.HeaderNames;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OpenIddict.Validation.AspNetCore;
using ForwardedHeadersOptions = G1.Identity.Mock.Settings.ForwardedHeadersOptions;
using SessionSettings = G1.Identity.Mock.Settings.SessionOptions;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>
    /// Configuración de los servicios del host del mock de identidad.
    /// </summary>
    public static class BuilderExtensions
    {
        /// <summary>
        /// Registra la configuración, las opciones validadas y los servicios de infraestructura.
        /// </summary>
        /// <param name="builder">Constructor de la aplicación web.</param>
        /// <returns>El constructor de la aplicación configurado.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="builder"/> es nulo.
        /// </exception>
        public static WebApplicationBuilder Configure(this WebApplicationBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            /* Leer Configuración */
            // WebApplication.CreateBuilder ya carga appsettings.json, appsettings.{Environment}.json
            // y variables de entorno en ese orden de prioridad.

            /* Configuración de telemetría */
            // Se conservan los proveedores y niveles definidos en appsettings.json.

            /* Registro de settings/options */
            builder.ConfigureIdentityOptions();

            /* Servicios de infraestructura */
            // Nota para DEV2/DEV3: el esquema de cookies (CookieAuthenticationDefaults.AuthenticationScheme)
            // debe registrarlo quien publique la autenticación real. DEV1 no lo añade aquí para no
            // duplicar AddCookie()/AddMockPersona() ni alterar la autenticación existente.
            builder.Services.AddAuthentication();
            builder.Services.AddAuthorization(PermissionPolicies.Configure);
            PermissionPolicies.RegisterResultHandler(builder.Services);
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<ISessionService, SessionService>();
            builder.Services.AddSingleton<IAuditService, AuditService>();
            builder.Services
                .AddSingleton<AuthorizationContextBinder>()
                .AddSingleton<IAuthorizationContextBinder>(provider =>
                    provider.GetRequiredService<AuthorizationContextBinder>())
                .AddScoped<IAuthorizationContextValidator, AuthorizationContextValidator>();

            builder.Services
                .AddSingleton<ContractDocumentProvider>()
                .AddSingleton<ContractDocumentTransformer>()
                .AddOpenApi(options =>
                {
                    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
                    options.AddDocumentTransformer<ContractDocumentTransformer>();
                })
                .AddProblemDetails()
                .AddExceptionHandler<GlobalExceptionHandler>()
                .ConfigureCors(builder.Configuration)
                .ConfigureRateLimiter(builder.Configuration)
                .ConfigureAntiforgery();

            return builder;
        }

        /// <summary>
        /// Compone los servicios específicos del host: persistencia, OpenIddict y clientes.
        /// </summary>
        /// <param name="builder">Constructor de la aplicación web.</param>
        /// <param name="configurePersistence">
        /// Registro opcional de persistencia. Si es nulo se usa la persistencia InMemory por defecto.
        /// Los tests pueden aportar aquí SQLite u otra configuración equivalente; el callback debe
        /// registrar el DbContext y OpenIddict Core (o reutilizar AddIdentityPersistence).
        /// </param>
        /// <returns>El constructor de la aplicación configurado.</returns>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="builder"/> es nulo.</exception>
        public static WebApplicationBuilder ConfigureIdentityHost(
            this WebApplicationBuilder builder,
            Action<IServiceCollection>? configurePersistence = null)
        {
            ArgumentNullException.ThrowIfNull(builder);

            var identityOptions = builder.Configuration
                .GetSection(Constants.Configuration.Identity)
                .Get<MockOptions>()
                ?? throw new InvalidOperationException("La configuración Identity es obligatoria.");
            ApplyConfiguredAuthority(identityOptions, builder.Configuration);

            var integrationClients = builder.Configuration
                .GetSection(Constants.Configuration.IntegrationClients)
                .Get<IntegrationClientsOptions>()
                ?? new IntegrationClientsOptions();
            builder.Services.AddSingleton(integrationClients);
            var deployment = builder.Configuration.GetDeployment();

            if (configurePersistence is null)
            {
                var accounts = builder.Configuration.GetLocalAccounts();
                builder.Services.AddIdentityPersistence(
                    sqlitePath: accounts.Enabled ? accounts.DatabasePath : null);
            }
            else
            {
                configurePersistence(builder.Services);
            }

            builder.Services
                .AddSingleton<ILogoutConfirmationContextStore, LogoutConfirmationContextStore>()
                .ConfigureOpenIddict(identityOptions, integrationClients.GetAllScopes(), deployment)
                .AddPersistentDataProtection(deployment);
            builder.Services.AddLocalAccounts(builder.Configuration);

            return builder;
        }

        /// <summary>
        /// Configura los esquemas de autenticación del host: cookie, persona mock y Bearer OpenIddict.
        /// </summary>
        /// <param name="builder">Constructor de la aplicación web.</param>
        /// <returns>El constructor de la aplicación configurado.</returns>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="builder"/> es nulo.</exception>
        public static WebApplicationBuilder AddIdentityHostAuthentication(this WebApplicationBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            const string smartScheme = @"G1.Smart";
            builder.Services
                .AddAuthentication(options =>
                {
                    options.DefaultScheme = smartScheme;
                    options.DefaultAuthenticateScheme = smartScheme;
                    options.DefaultChallengeScheme = smartScheme;
                    options.DefaultForbidScheme = smartScheme;
                })
                .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddSessionCookie()
                .AddMockPersona()
                .AddPolicyScheme(
                    smartScheme,
                    @"Cookie o Bearer",
                    options => options.ForwardDefaultSelector = context =>
                    {
                        // Un Authorization presente se valida siempre como Bearer: una
                        // cabecera inválida no cae a ninguna cookie.
                        if (context.Request.Headers.ContainsKey(HeaderNames.Authorization))
                        {
                            return OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
                        }

                        return context.Request.Cookies.ContainsKey(Constants.SessionCookie.Name)
                            ? Constants.SessionCookie.Scheme
                            : CookieAuthenticationDefaults.AuthenticationScheme;
                    });

            return builder;
        }

        private static WebApplicationBuilder ConfigureIdentityOptions(this WebApplicationBuilder builder)
        {
            builder.Services.AddOptionsWithValidateOnStart<MockOptions>()
                .Bind(builder.Configuration.GetSection(Constants.Configuration.Identity))
                .ValidateDataAnnotations()
                .Validate(
                    options => options.Issuer is { IsAbsoluteUri: true } issuer
                        && string.Equals(issuer.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase),
                    IdentityMessages.IssuerMustBeHttps);

            builder.Services.PostConfigure<MockOptions>(
                options => ApplyConfiguredAuthority(options, builder.Configuration));

            builder.Services.AddOptionsWithValidateOnStart<OpenIdConnectOptions>()
                .Bind(builder.Configuration.GetSection(Constants.Configuration.Lifetimes))
                .ValidateDataAnnotations();

            builder.Services.AddOptionsWithValidateOnStart<SessionSettings>()
                .Bind(builder.Configuration.GetSection(Constants.Configuration.Session))
                .ValidateDataAnnotations()
                .Validate(
                    options => options.IdleTimeout < options.AbsoluteTimeout,
                    IdentityMessages.IdleLessThanAbsolute);

            builder.Services.AddOptionsWithValidateOnStart<CorsOptions>()
                .Bind(builder.Configuration.GetSection(Constants.Configuration.Cors))
                .Validate(
                    options => options.AllowedOrigins.All(IsNotWildcard),
                    IdentityMessages.AllowedOriginsNoWildcard)
                .Validate(
                    options => options.AllowedOrigins.All(IsExactHttpsOrigin),
                    IdentityMessages.AllowedOriginsMustBeAbsolute);

            builder.Services.AddOptionsWithValidateOnStart<ForwardedHeadersOptions>()
                .Bind(builder.Configuration.GetSection(Constants.Configuration.ForwardedHeaders))
                .ValidateDataAnnotations()
                .Validate(
                    options => !options.Enabled
                        || options.TrustAppServiceFrontEnd
                        || options.KnownProxies.Count > 0
                        || options.KnownNetworks.Count > 0,
                    IdentityMessages.ForwardedHeadersTrustRequired)
                .Validate(
                    options => ForwardedHeadersConfiguration.IsAppServiceTrustValid(options, builder.Configuration),
                    IdentityMessages.ForwardedHeadersAppServiceInvalid)
                .Validate(
                    options => options.KnownProxies.All(proxy =>
                        ForwardedHeadersConfiguration.TryParseProxy(proxy, out _)),
                    IdentityMessages.ForwardedHeadersInvalidProxy)
                .Validate(
                    options => options.KnownNetworks.All(network =>
                        ForwardedHeadersConfiguration.TryParseNetwork(network, out _)),
                    IdentityMessages.ForwardedHeadersInvalidNetwork)
                .Validate(
                    options => options.AllowedHosts.All(host =>
                        ForwardedHeadersConfiguration.IsValidAllowedHost(host)),
                    IdentityMessages.ForwardedHeadersInvalidHost);

            // El middleware de ASP.NET Core lee estas opciones desde DI. Se mapean siempre para que
            // variables como ASPNETCORE_FORWARDEDHEADERS_ENABLED no activen la confianza por defecto
            // del framework con cabeceras que esta aplicación no ha autorizado.
            builder.Services.AddOptions<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>()
                .Configure<IOptions<ForwardedHeadersOptions>>((options, settings) =>
                    ForwardedHeadersConfiguration.Apply(options, settings.Value));

            return builder;
        }

        private static IServiceCollection ConfigureCors(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var origins = configuration
                .GetSection(Constants.Configuration.Cors)
                .Get<CorsOptions>()?
                .AllowedOrigins
                ?? Array.Empty<string>();

            services.AddCors(options =>
            {
                options.AddPolicy(
                    Constants.Policies.Cors,
                    policy => policy
                        .WithOrigins(origins.ToArray())
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials());
            });

            return services;
        }

        private static IServiceCollection ConfigureRateLimiter(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var limits = configuration.GetSection(@"Identity:RateLimits");
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = async (context, cancellationToken) =>
                {
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    {
                        ProblemResponseWriter.SetRetryAfter(context.HttpContext.Response, retryAfter);
                    }

                    await ProblemResponseWriter.WriteAsync(
                        context.HttpContext,
                        StatusCodes.Status429TooManyRequests,
                        Constants.ErrorCodes.RateLimited,
                        cancellationToken);
                };

                AddFixedWindowPolicy(options, Constants.Policies.Authorization, limits.GetValue(@"Authorization", Constants.RateLimits.AuthorizationPermitLimit));
                AddFixedWindowPolicy(options, Constants.Policies.Token, limits.GetValue(@"Token", Constants.RateLimits.TokenPermitLimit));
                AddFixedWindowPolicy(options, Constants.Policies.MockLogin, Constants.RateLimits.MockLoginPermitLimit);
                AddFixedWindowPolicy(options, Constants.Policies.Registration, Constants.RateLimits.RegistrationPermitLimit);
                AddFixedWindowPolicy(options, Constants.Policies.Summary, limits.GetValue(@"Summary", Constants.RateLimits.SummaryPermitLimit));
            });

            return services;
        }

        private static void AddFixedWindowPolicy(RateLimiterOptions options, string policyName, int permitLimit)
        {
            // Una ventana por dirección IP: un cliente no agota el límite de los demás.
            options.AddPolicy(policyName, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromSeconds(Constants.RateLimits.WindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                }));
        }

        private static IServiceCollection ConfigureAntiforgery(this IServiceCollection services)
        {
            services.AddAntiforgery(options =>
            {
                options.HeaderName = Constants.Headers.AntiforgeryToken;
                options.Cookie.Name = Constants.Antiforgery.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.SuppressXFrameOptionsHeader = true;
            });

            return services;
        }

        private static void ApplyConfiguredAuthority(MockOptions options, IConfiguration configuration)
        {
            if (options.Authority is not null)
            {
                options.Issuer = options.Authority;
                return;
            }

            var environmentAuthority = configuration[Constants.Configuration.OidcAuthority];
            if (!string.IsNullOrWhiteSpace(environmentAuthority))
            {
                options.Issuer = new Uri(environmentAuthority, UriKind.Absolute);
            }
        }

        private static bool IsNotWildcard(string origin)
        {
            return !string.Equals(origin, @"*", StringComparison.Ordinal);
        }

        private static bool IsExactHttpsOrigin(string origin)
        {
            return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrEmpty(uri.UserInfo)
                && string.IsNullOrEmpty(uri.Query)
                && string.IsNullOrEmpty(uri.Fragment)
                && string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal);
        }
    }
}
