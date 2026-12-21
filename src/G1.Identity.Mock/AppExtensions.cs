using System.IO;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Middleware;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.Http;
using G1.Identity.Mock.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using ForwardedHeadersOptions = G1.Identity.Mock.Settings.ForwardedHeadersOptions;

namespace G1.Identity.Mock.Extensions
{
    /// <summary>
    /// Configuración del pipeline de peticiones del mock de identidad.
    /// </summary>
    public static class AppExtensions
    {
        /// <summary>
        /// Inicializa una sola vez la persistencia, los fixtures y los clientes del host.
        /// En Production no se siembran fixtures ni se registra el cliente mock; los clientes
        /// intergrupales configurados sí se inicializan.
        /// </summary>
        /// <param name="app">Instancia de la aplicación web.</param>
        /// <param name="cancellationToken">Token de cancelación de la inicialización.</param>
        /// <returns>La aplicación inicializada para encadenamiento fluido.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="app"/> es nulo.
        /// </exception>
        public static async Task<WebApplication> InitializeIdentityHostAsync(
            this WebApplication app,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(app);

            await PersistenceExtensions.InitializePersistenceAsync(app.Services, cancellationToken);
            await PersistenceExtensions.InitializeSeedDataAsync(app.Services, app.Environment, cancellationToken);
            await MockClients.InitializeAsync(app.Services, app.Environment, cancellationToken);
            await IntegrationClients.InitializeAsync(
                app.Services,
                app.Services.GetRequiredService<IntegrationClientsOptions>(),
                app.Environment,
                cancellationToken);

            return app;
        }

        /// <summary>
        /// Registra el manejador de excepciones, la correlación, la seguridad, CORS,
        /// la protección antiforgery y la limitación de peticiones.
        /// </summary>
        /// <remarks>
        /// La inicialización del host —persistencia, seed, MockClients e IntegrationClients—
        /// ya se ejecuta internamente mediante <see cref="InitializeIdentityHostAsync"/>.
        /// Los llamadores no deben invocarla de nuevo ni repetir esas inicializaciones.
        /// </remarks>
        /// <param name="app">Instancia de la aplicación web.</param>
        /// <param name="cancellationToken">Token de cancelación de la inicialización.</param>
        /// <returns>La aplicación configurada para encadenamiento fluido.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="app"/> es nulo.
        /// </exception>
        public static async Task<WebApplication> UseMiddlewaresAsync(
            this WebApplication app,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(app);

            // Debe ejecutarse antes de autenticación, CORS y OpenIddict para que el esquema y
            // el host efectivos reflejen únicamente al proxy inverso de confianza.
            var forwardedHeaders = app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
            if (forwardedHeaders.Enabled)
            {
                app.UseForwardedHeaders();
            }

            await app.InitializeIdentityHostAsync(cancellationToken);
            app.UseExceptionHandler();
            app.UseMiddleware<CorrelationIdMiddleware>();
            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseCors(Constants.Policies.Cors);
            app.UseTestAccess();
            app.UseMiddleware<OAuthAuthorizationErrorMiddleware>();

            // T030: el build del selector solo se publica en Development/Testing y
            // se sirve desde una ruta interna distinta de /api/v1/identity.
            if (app.Environment.IsDevelopment()
                || string.Equals(
                    app.Environment.EnvironmentName,
                    Constants.Environments.Testing,
                    StringComparison.OrdinalIgnoreCase))
            {
                var webRoot = app.Environment.WebRootPath
                    ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
                var selectorRoot = Path.Combine(webRoot, "selector");

                if (Directory.Exists(selectorRoot))
                {
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(selectorRoot),
                        RequestPath = new PathString(Constants.Paths.SelectorAssets),
                        OnPrepareResponse = response =>
                            response.Context.Response.Headers[Constants.Headers.CacheControl] =
                                Constants.OpenApi.CacheControl,
                    });
                }
            }

            app.UseAuthentication();
            app.UseAuthorization();
            app.UseAntiforgery();
            app.UseRateLimiter();

            if (!app.Services.GetRequiredService<IOptions<CorsOptions>>().Value.AllowedOrigins.Any())
            {
                app.Logger.LogWarning(
                    "No hay orígenes CORS configurados; las peticiones de origen cruzado se rechazarán.");
            }

            return app;
        }

        /// <summary>
        /// Registra los endpoints declarados mediante <see cref="IEndpointDefinition"/>.
        /// </summary>
        /// <param name="app">Instancia de la aplicación web.</param>
        /// <returns>La aplicación configurada para encadenamiento fluido.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="app"/> es nulo.
        /// </exception>
        public static WebApplication UseRegisterEndpointDefinitions(this WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);

            var definitions = typeof(AppExtensions).Assembly
                .GetTypes()
                .Where(type => type.IsAssignableTo(typeof(IEndpointDefinition))
                    && type is { IsAbstract: false, IsInterface: false })
                .Select(type => Activator.CreateInstance(type, nonPublic: true))
                .OfType<IEndpointDefinition>();

            foreach (var definition in definitions)
            {
                definition.RegisterEndpoints(app);
            }

            return app;
        }
    }

    /// <summary>
    /// Contrato interno para registrar grupos de endpoints Minimal API.
    /// </summary>
    internal interface IEndpointDefinition
    {
        /// <summary>
        /// Registra los endpoints de una característica en la aplicación.
        /// </summary>
        /// <param name="app">Instancia de la aplicación web.</param>
        void RegisterEndpoints(WebApplication app);
    }
}
