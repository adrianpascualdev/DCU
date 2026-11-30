using System.Security.Cryptography;
using System.Text;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba el inicio del flujo Authorization Code con PKCE S256 y su derivación al selector.
    /// </summary>
    public sealed class PkceFlowTests
    {
        /// <summary>
        /// Redirige al selector con el contexto opaco generado por OpenIddict cuando no existe una cookie de persona.
        /// </summary>
        [Fact]
        public async Task AuthorizationWithS256RedirectsToSelectorWithOpaqueRequestUri()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var verifier = "verificador-pkce-seguro-para-pruebas-123456789";
            var challenge = CreateS256Challenge(verifier);

            using var initialResponse = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20profile%20identity.api&state=estado-prueba&nonce=nonce-prueba&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.Redirect, initialResponse.StatusCode);
            var cachedRequestLocation = Assert.Single(initialResponse.Headers.GetValues("Location"));
            using var response = await host.Client.GetAsync(cachedRequestLocation, cancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
            var location = Assert.Single(response.Headers.GetValues("Location"));
            var selectorUri = new Uri(host.Client.BaseAddress!, location);
            Assert.Equal("/identity/select-persona", selectorUri.AbsolutePath);
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(selectorUri.Query);
            Assert.Equal(MockClients.ClientId, query["clientId"].ToString());
            Assert.StartsWith("urn:ietf:params:oauth:request_uri:", query["requestUri"].ToString(), StringComparison.Ordinal);
            Assert.True(response.Headers.Contains("Set-Cookie"));
        }

        /// <summary>
        /// Rechaza solicitudes que intentan usar el método PKCE prohibido <c>plain</c>.
        /// </summary>
        [Fact]
        public async Task AuthorizationRejectsPlainPkceMethod()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);

            using var response = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid&code_challenge=verificador&code_challenge_method=plain",
                cancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("invalid_request", body, StringComparison.Ordinal);
        }

        private static string CreateS256Challenge(string verifier)
        {
            return Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
                SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        }

        private sealed class OidcHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly CancellationToken _cancellationToken;

            private OidcHost(WebApplication app, HttpClient client, CancellationToken cancellationToken)
            {
                _app = app;
                Client = client;
                _cancellationToken = cancellationToken;
            }

            internal HttpClient Client { get; }

            internal static async Task<OidcHost> CreateAsync(CancellationToken cancellationToken)
            {
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = Array.Empty<string>(),
                    ContentRootPath = AppContext.BaseDirectory,
                    EnvironmentName = "Testing",
                });
                builder.Configuration.AddJsonFile(
                    Path.Combine(AppContext.BaseDirectory, "appsettings.mock.json"),
                    optional: false);
                builder.WebHost.UseUrls("https://127.0.0.1:0");
                builder.Configure();
                builder.Services
                    .AddAuthentication()
                    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
                    .AddMockPersona();

                var app = builder.Build();
                (await app.UseMiddlewaresAsync(cancellationToken)).UseRegisterEndpointDefinitions();
                await app.StartAsync(cancellationToken);

                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                };
                var client = new HttpClient(handler)
                {
                    BaseAddress = new Uri(app.Urls.Single()),
                };
                return new OidcHost(app, client, cancellationToken);
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _app.StopAsync(_cancellationToken);
                await _app.DisposeAsync();
            }
        }
    }
}
