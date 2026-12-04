using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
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
            builder.Configure();
            builder.Services.AddIdentityPersistence($"SelectorBrowser_{Guid.NewGuid():N}");
            builder.Services.AddAuthentication().AddCookie(CookieAuthenticationDefaults.AuthenticationScheme).AddMockPersona();

            // El binder del host es interno; solo las pruebas de contrato son un ensamblado amigo.
            _binderType = builder.Services.Single(service =>
                service.ServiceType.FullName == "G1.Identity.Mock.Endpoints.IAuthorizationContextBinder").ServiceType;

            _app = builder.Build();
            PersistenceExtensions.InitializePersistence(_app.Services);
            using (var scope = _app.Services.CreateScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                await SeedData.EnsureSeedDataAsync(database, cancellationToken);
            }

            // Destino mínimo exclusivo de este fixture aislado: el objetivo es comprobar el POST
            // del selector, el 303, el contexto, el antiforgery y el almacenamiento. No es
            // evidencia del flujo OAuth real, que cubren AuthorizationFlowSpecs con un host real.
            _app.Use(async (context, next) =>
            {
                if (context.Request.Path.Equals("/connect/authorize", StringComparison.Ordinal))
                {
                    context.Response.StatusCode = StatusCodes.Status200OK;
                    context.Response.ContentType = "text/html";
                    await context.Response.WriteAsync(
                        "<!doctype html><html lang=\"es\"><title>fixture-only</title></html>",
                        cancellationToken);
                    return;
                }

                await next();
            });

            (await _app.UseMiddlewaresAsync(cancellationToken)).UseRegisterEndpointDefinitions();
            _app.MapMockPersonaEndpoints();
            await _app.StartAsync(cancellationToken);
        }

        internal async Task<(string Url, Cookie Cookie)> PrepareSelectionAsync(CancellationToken cancellationToken)
        {
            using var scope = _app!.Services.CreateScope();
            var services = scope.ServiceProvider;
            var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
            var tokens = services.GetRequiredService<IOpenIddictTokenManager>();
            var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = ClientId,
                ClientType = OpenIddictConstants.ClientTypes.Public,
            }, cancellationToken);
            var referenceId = Guid.NewGuid().ToString("N");
            var token = await tokens.CreateAsync(new OpenIddictTokenDescriptor
            {
                ApplicationId = await applications.GetIdAsync(application, cancellationToken),
                ExpirationDate = DateTimeOffset.UtcNow.AddMinutes(5),
                ReferenceId = referenceId,
                Status = OpenIddictConstants.Statuses.Valid,
                Type = OpenIddictConstants.TokenTypeIdentifiers.Private.RequestToken,
            }, cancellationToken);
            var request = new OpenIddictRequest
            {
                ClientId = ClientId,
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
