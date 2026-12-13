using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using Microsoft.Playwright;
using OpenIddict.Abstractions;
using Cookie = Microsoft.Playwright.Cookie;

namespace G1.Identity.E2E
{
    /// <summary>
    /// Aloja los endpoints del selector con persistencia y personas reales del mock.
    /// </summary>
    internal sealed class SelectorHostFixture : IAsyncDisposable
    {
        internal const string SelectorPath = "/identity/select-persona";
        internal const string AuthorizePath = "/connect/authorize";
        internal const string ClientId = "selector-browser-tests";

        private readonly DirectoryInfo _webRoot = Directory.CreateTempSubdirectory("g1-selector-");
        private X509Certificate2? _certificate;
        private WebApplication? _app;
        private Type? _binderType;

        internal async Task StartAsync(CancellationToken cancellationToken, bool publishSelectorBuild = true)
        {
            var repository = SelectorBrowserFixture.FindRepository();
            if (publishSelectorBuild)
            {
                var buildDirectory = Path.Combine(repository, "src", "G1.Identity.Mock.Ui", "dist");
                var selectorDirectory = Path.Combine(_webRoot.FullName, "selector");
                // Reproduce el layout de publicación en un webroot aislado, usando el build de CI.
                foreach (var source in Directory.EnumerateFiles(buildDirectory, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(selectorDirectory, Path.GetRelativePath(buildDirectory, source));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(source, target);
                }
            }

            using var key = RSA.Create(2048);
            var certificateRequest = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var subjectAlternativeName = new SubjectAlternativeNameBuilder();
            subjectAlternativeName.AddIpAddress(IPAddress.Loopback);
            certificateRequest.CertificateExtensions.Add(subjectAlternativeName.Build());
            using var generated = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
            // Schannel necesita una clave importada para completar el handshake de Kestrel.
            _certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), password: null);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = Path.Combine(repository, "src", "G1.Identity.Mock"),
                EnvironmentName = "Testing",
                WebRootPath = _webRoot.FullName,
            });
            builder.WebHost.ConfigureKestrel(options =>
                options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(_certificate)));
            // Misma composición de autenticación que el host real: cookie, persona mock y
            // G1.Smart. Evita duplicar AddAuthentication/AddCookie/AddMockPersona en el fixture.
            builder.Configure().ConfigureIdentityHost(services => services.AddIdentityPersistence($"SelectorBrowser_{Guid.NewGuid():N}")).AddIdentityHostAuthentication();

            // El binder del host es interno; solo las pruebas de contrato son un ensamblado amigo.
            _binderType = builder.Services.Single(service =>
                service.ServiceType.FullName == "G1.Identity.Mock.Endpoints.IAuthorizationContextBinder").ServiceType;

            _app = builder.Build();
            // El fixture no emula el proveedor OAuth: la navegación del selector hacia
            // /connect/authorize se completa en el propio fixture antes de OpenIddict.
            // Así se evita que un request token sintético sin payload provoque un 500
            // en un host aislado que no pretende validar el runtime de autorización.
            UseFixtureAuthorizationStub(_app);
            (await _app.UseMiddlewaresAsync(cancellationToken)).UseRegisterEndpointDefinitions();
            _app.MapMockPersonaEndpoints();
            UsesAuthorizeStub = MapAuthorizeStubWhenMissing(_app);
            await _app.StartAsync(cancellationToken);
        }

        /// <summary>
        /// Intercepta la navegación del fixture hacia <see cref="AuthorizePath"/> antes de
        /// que OpenIddict procese la petición. Solo completa la navegación 303 del selector;
        /// no emula el flujo de autorización ni sustituye las pruebas OAuth reales.
        /// </summary>
        /// <param name="app">Instancia de la aplicación web del fixture.</param>
        internal static void UseFixtureAuthorizationStub(WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);
            app.Use(async (context, next) =>
            {
                if (HttpMethods.IsGet(context.Request.Method)
                    && context.Request.Path.Equals(AuthorizePath, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(context.Request.Query["request_uri"]))
                {
                    context.Response.StatusCode = StatusCodes.Status200OK;
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync("fixture-only", context.RequestAborted);
                    return;
                }

                await next(context);
            });
        }

        /// <summary>
        /// Indica si el host aislado recibió el stub de <c>/connect/authorize</c>; es decir, si
        /// ningún host real registró ya esa ruta para GET.
        /// </summary>
        internal bool UsesAuthorizeStub { get; private set; }

        internal static bool MapAuthorizeStubWhenMissing(WebApplication app)
        {
            var authorizationRegistered = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Any(endpoint =>
                    string.Equals(endpoint.RoutePattern.RawText?.Trim('/'), AuthorizePath.Trim('/'),
                        StringComparison.OrdinalIgnoreCase)
                    && (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is not { Count: > 0 } methods
                        || methods.Contains(HttpMethods.Get, StringComparer.OrdinalIgnoreCase)));

            if (!authorizationRegistered)
            {
                // Solo completa la navegación 303 en el host aislado, sin emular OAuth.
                app.MapGet(AuthorizePath, () => Results.Text("fixture-only", "text/plain"));
                return true;
            }

            return false;
        }

        /// <summary>
        /// Comprueba que el identificador del <c>request_uri</c> resuelve un request token por su
        /// <c>ReferenceId</c>, que es lo que exigen los hosts que no aplican el respaldo por id interno.
        /// </summary>
        /// <param name="requestUri">URN del request token usado por el selector.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns><see langword="true"/> si el token existe y es un request token.</returns>
        internal async Task<bool> RequestUriReferencesRequestTokenAsync(
            string requestUri,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(requestUri);

            const string prefix = @"urn:ietf:params:oauth:request_uri:";
            if (!requestUri.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            using var scope = _app!.Services.CreateScope();
            var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
            var token = await tokens.FindByReferenceIdAsync(requestUri[prefix.Length..], cancellationToken);
            return token is not null && await tokens.HasTypeAsync(
                token,
                OpenIddictConstants.TokenTypeIdentifiers.Private.RequestToken,
                cancellationToken);
        }

        internal async Task<(string Url, Cookie Cookie)> PrepareSelectionAsync(
            CancellationToken cancellationToken,
            string clientId = ClientId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

            using var scope = _app!.Services.CreateScope();
            var services = scope.ServiceProvider;
            var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
            var tokens = services.GetRequiredService<IOpenIddictTokenManager>();
            var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = clientId,
                ClientType = OpenIddictConstants.ClientTypes.Public,
            }, cancellationToken);

            // El host real resuelve el request_uri exclusivamente por ReferenceId. Usar el id
            // interno de la entidad solo funcionaba con el respaldo FindByIdAsync del binder.
            var referenceId = Guid.NewGuid().ToString("N");
            await tokens.CreateAsync(new OpenIddictTokenDescriptor
            {
                ApplicationId = await applications.GetIdAsync(application, cancellationToken),
                ExpirationDate = DateTimeOffset.UtcNow.AddMinutes(5),
                ReferenceId = referenceId,
                Status = OpenIddictConstants.Statuses.Valid,
                Type = OpenIddictConstants.TokenTypeIdentifiers.Private.RequestToken,
            }, cancellationToken);
            var request = new OpenIddictRequest
            {
                ClientId = clientId,
                RequestUri = $"urn:ietf:params:oauth:request_uri:{referenceId}",
            };

            var context = new DefaultHttpContext();
            var binder = services.GetRequiredService(_binderType!);
            var bind = _binderType!.GetMethod("BindContextAsync")!;
            var binding = (Task<bool>)bind.Invoke(binder, [context, request, cancellationToken])!;
            Assert.True(await binding);

            var setCookie = SetCookieHeaderValue.Parse(context.Response.Headers.SetCookie.Single());
            var origin = new Uri(_app.Urls.Single());
            var url = QueryHelpers.AddQueryString(new Uri(origin, SelectorPath).AbsoluteUri, new Dictionary<string, string?>
            {
                ["requestUri"] = request.RequestUri,
                ["clientId"] = request.ClientId,
            });
            return (url, new Cookie
            {
                Name = setCookie.Name.ToString(),
                Value = setCookie.Value.ToString(),
                Domain = origin.Host,
                Path = setCookie.Path.ToString(),
                HttpOnly = setCookie.HttpOnly,
                Secure = setCookie.Secure,
                SameSite = SameSiteAttribute.Lax,
            });
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_app is not null)
                {
                    await _app.DisposeAsync();
                }
            }
            finally
            {
                _certificate?.Dispose();
                _webRoot.Delete(recursive: true);
            }
        }
    }
}
