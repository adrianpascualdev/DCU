using System.Security.Cryptography;
using System.Net;
using System.Text;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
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

        [Fact]
        public async Task AuthorizationRejectsMissingCodeChallenge()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);

            using var response = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid&code_challenge_method=S256",
                cancellationToken);

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_request", cancellationToken);
        }

        [Fact]
        public async Task AuthorizationRejectsUnsupportedPkceMethod()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);

            using var response = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid&code_challenge=verificador&code_challenge_method=unsupported",
                cancellationToken);

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_request", cancellationToken);
        }

        [Fact]
        public async Task TokenExchangeRejectsMissingCodeVerifier()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var code = await IssueAuthorizationCodeAsync(host, cancellationToken);

            using var response = await host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = MockClients.ClientId,
                    ["code"] = code.Code,
                    ["redirect_uri"] = MockClients.RedirectUri,
                }),
                cancellationToken);

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_request", cancellationToken);
        }

        [Fact]
        public async Task TokenExchangeRejectsIncorrectCodeVerifier()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var code = await IssueAuthorizationCodeAsync(host, cancellationToken);

            using var response = await host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = MockClients.ClientId,
                    ["code"] = code.Code,
                    ["redirect_uri"] = MockClients.RedirectUri,
                    ["code_verifier"] = "verificador-incorrecto-para-pruebas-123456789",
                }),
                cancellationToken);

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_grant", cancellationToken);
        }

        [Fact]
        public async Task TokenExchangeRejectsReusedAuthorizationCode()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueAuthorizationCodeAsync(host, cancellationToken);

            using var first = await ExchangeCodeAsync(host, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, first.StatusCode);
            using var reuse = await ExchangeCodeAsync(host, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
            await AssertOAuthErrorWithoutTokensAsync(reuse, "invalid_grant", cancellationToken);
        }

        [Fact]
        public async Task AuthorizationRejectsUnregisteredRedirectUri()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var verifier = "verificador-pkce-seguro-para-pruebas-123456789";
            var challenge = CreateS256Challenge(verifier);

            using var response = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString("https://localhost:3000/unregistered")}&response_type=code&scope=openid&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_request", cancellationToken);
        }

        [Fact]
        public async Task TokenExchangeRejectsDifferentRedirectUri()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueAuthorizationCodeAsync(host, cancellationToken);

            using var response = await ExchangeCodeAsync(host, issued, "https://localhost:3000/other", MockClients.ClientId, cancellationToken);
            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_grant", cancellationToken);
        }

        [Fact]
        public async Task AuthorizationRejectsUnknownClient()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var verifier = "verificador-pkce-seguro-para-pruebas-123456789";
            var challenge = CreateS256Challenge(verifier);

            using var response = await host.Client.GetAsync(
                $"/connect/authorize?client_id=unknown-client&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_request", cancellationToken);
        }

        private static async Task<IssuedAuthorizationCode> IssueAuthorizationCodeAsync(OidcHost host, CancellationToken cancellationToken)
        {
            const string verifier = "verificador-pkce-seguro-para-pruebas-123456789";
            var challenge = CreateS256Challenge(verifier);
            using var authorize = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await host.Client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(host.Client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await host.Client.GetAsync(selector.PathAndQuery, cancellationToken);
            var html = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = ExtractAttribute(html, "data-antiforgery");
            using var selection = await host.Client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = query["requestUri"].ToString(),
                    ["clientId"] = MockClients.ClientId,
                    ["personaKey"] = "admin.club",
                    ["__RequestVerificationToken"] = antiforgery,
                }),
                cancellationToken);
            using var authorization = await host.Client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            return new IssuedAuthorizationCode(
                QueryHelpers.ParseQuery(authorization.Headers.Location!.Query)["code"].ToString(),
                verifier);
        }

        private static Task<HttpResponseMessage> ExchangeCodeAsync(
            OidcHost host,
            IssuedAuthorizationCode issued,
            string redirectUri,
            string clientId,
            CancellationToken cancellationToken)
        {
            return host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = clientId,
                    ["code"] = issued.Code,
                    ["redirect_uri"] = redirectUri,
                    ["code_verifier"] = issued.Verifier,
                }),
                cancellationToken);
        }

        private static async Task AssertOAuthErrorWithoutTokensAsync(
            HttpResponseMessage response,
            string error,
            CancellationToken cancellationToken)
        {
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains(error, body, StringComparison.Ordinal);
            Assert.DoesNotContain("access_token", body, StringComparison.Ordinal);
            Assert.DoesNotContain("id_token", body, StringComparison.Ordinal);
            Assert.DoesNotContain("refresh_token", body, StringComparison.Ordinal);
        }

        private static string ExtractAttribute(string html, string attribute)
        {
            var marker = $"{attribute}=\"";
            var start = html.IndexOf(marker, StringComparison.Ordinal);
            Assert.NotEqual(-1, start);
            start += marker.Length;
            var end = html.IndexOf('"', start);
            Assert.NotEqual(-1, end);
            return System.Net.WebUtility.HtmlDecode(html[start..end]);
        }

        private sealed record IssuedAuthorizationCode(string Code, string Verifier);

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
                    UseCookies = true,
                    CookieContainer = new CookieContainer(),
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
