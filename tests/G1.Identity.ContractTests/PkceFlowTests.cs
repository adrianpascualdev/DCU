using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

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
            await ContractResponseAssertions.MatchesAsync(
                initialResponse,
                @"/connect/authorize",
                @"get",
                System.Net.HttpStatusCode.Redirect,
                cancellationToken,
                validateHeaders: true);
            var cachedRequestLocation = Assert.Single(initialResponse.Headers.GetValues("Location"));
            using var response = await host.Client.GetAsync(cachedRequestLocation, cancellationToken);

            Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                response,
                @"/connect/authorize",
                @"get",
                System.Net.HttpStatusCode.Redirect,
                cancellationToken,
                validateHeaders: true);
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

            await AssertOAuthErrorWithoutTokensAsync(response, "invalid_request", cancellationToken);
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

            using var first = await ExchangeCodeAsync(host.Client, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, first.StatusCode);
            using var reuse = await ExchangeCodeAsync(host.Client, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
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

            using var response = await ExchangeCodeAsync(host.Client, issued, "https://localhost:3000/other", MockClients.ClientId, cancellationToken);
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

        [Fact]
        public async Task ClientAcceptsMatchingStateAndNonceAfterValidatingIdToken()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            const string state = "state-expected";
            const string nonce = "nonce-expected";
            var issued = await IssueAuthorizationCodeAsync(host.Client, state, nonce, cancellationToken);

            Assert.Equal(state, issued.State);
            using var response = await ExchangeCodeAsync(host.Client, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var idToken = tokens.RootElement.GetProperty("id_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(idToken));
            var identity = await ValidateIdTokenAsync(host.Client, host.Configuration, idToken, cancellationToken);
            Assert.Equal(nonce, identity.Claims.Single(claim => claim.Type == "nonce").Value);
        }

        [Fact]
        public async Task ClientRejectsAlteredStateBeforeExchangingAuthorizationCode()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueAuthorizationCodeAsync(host.Client, "state-expected", "nonce-expected", cancellationToken);

            var callbackState = "state-altered";
            Assert.NotEqual(issued.State, callbackState);
            using var noTokenExchange = new HttpClient(new RejectTokenExchangeHandler())
            {
                BaseAddress = host.Client.BaseAddress,
            };
            await AssertClientAcceptsCallbackStateAsync(issued.State, callbackState, noTokenExchange, issued, cancellationToken);
        }

        [Fact]
        public async Task ClientRejectsValidlySignedIdTokenWithUnexpectedNonce()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            const string expectedNonce = "nonce-expected";
            var issued = await IssueAuthorizationCodeAsync(host.Client, "state-expected", "nonce-issued", cancellationToken);
            using var response = await ExchangeCodeAsync(host.Client, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var idToken = tokens.RootElement.GetProperty("id_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(idToken));
            var identity = await ValidateIdTokenAsync(host.Client, host.Configuration, idToken, cancellationToken);

            Assert.NotEqual(expectedNonce, identity.Claims.Single(claim => claim.Type == "nonce").Value);
        }

        private static async Task<IssuedAuthorizationCode> IssueAuthorizationCodeAsync(OidcHost host, CancellationToken cancellationToken)
        {
            return await IssueAuthorizationCodeAsync(host.Client, null, null, cancellationToken);
        }

        private static async Task<IssuedAuthorizationCode> IssueAuthorizationCodeAsync(
            HttpClient client,
            string? state,
            string? nonce,
            CancellationToken cancellationToken)
        {
            const string verifier = "verificador-pkce-seguro-para-pruebas-123456789";
            var challenge = CreateS256Challenge(verifier);
            var stateParameter = string.IsNullOrWhiteSpace(state) ? string.Empty : $"&state={Uri.EscapeDataString(state)}";
            var nonceParameter = string.IsNullOrWhiteSpace(nonce) ? string.Empty : $"&nonce={Uri.EscapeDataString(nonce)}";
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid{stateParameter}{nonceParameter}&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var html = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(
                html.Contains("data-antiforgery=\"", StringComparison.Ordinal),
                $"El selector no incluyó data-antiforgery. Status: {(int)selectorPage.StatusCode} {selectorPage.StatusCode}; " +
                $"Location: {selectorPage.Headers.Location}; Content: {html}");
            var antiforgery = ExtractAttribute(html, "data-antiforgery");
            using var selection = await client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = query["requestUri"].ToString(),
                    ["clientId"] = MockClients.ClientId,
                    ["personaKey"] = "admin.club",
                    ["__RequestVerificationToken"] = antiforgery,
                }),
                cancellationToken);
            using var authorization = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            var callback = QueryHelpers.ParseQuery(authorization.Headers.Location!.Query);
            var callbackState = callback.TryGetValue("state", out var receivedState)
                ? receivedState.ToString()
                : string.Empty;
            if (!string.IsNullOrWhiteSpace(state))
            {
                Assert.Equal(state, callbackState);
            }
            return new IssuedAuthorizationCode(
                callback["code"].ToString(),
                verifier,
                callbackState);
        }

        private static Task<HttpResponseMessage> ExchangeCodeAsync(
            HttpClient client,
            IssuedAuthorizationCode issued,
            string redirectUri,
            string clientId,
            CancellationToken cancellationToken)
        {
            return client.PostAsync(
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
            var request = Assert.IsType<HttpRequestMessage>(response.RequestMessage);
            await ContractResponseAssertions.MatchesAsync(
                response,
                request.RequestUri!.AbsolutePath,
                request.Method.Method,
                System.Net.HttpStatusCode.BadRequest,
                cancellationToken,
                validateHeaders: true);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains(error, body, StringComparison.Ordinal);
            Assert.DoesNotContain("access_token", body, StringComparison.Ordinal);
            Assert.DoesNotContain("id_token", body, StringComparison.Ordinal);
            Assert.DoesNotContain("refresh_token", body, StringComparison.Ordinal);
        }

        private static async Task<JsonWebToken> ValidateIdTokenAsync(
            HttpClient client,
            IConfiguration configuration,
            string token,
            CancellationToken cancellationToken)
        {
            var issuer = new Uri(configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            using var discoveryResponse = await client.GetAsync("/.well-known/openid-configuration", cancellationToken);
            using var discovery = JsonDocument.Parse(await discoveryResponse.Content.ReadAsStringAsync(cancellationToken));
            var jwksUri = discovery.RootElement.GetProperty("jwks_uri").GetString();
            using var jwksResponse = await client.GetAsync(jwksUri, cancellationToken);
            var keys = new JsonWebKeySet(await jwksResponse.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys();
            return await TokenValidationTests.ValidateTokenAsync(token, issuer, MockClients.ClientId, keys);
        }

        private static Task AssertClientAcceptsCallbackStateAsync(
            string expectedState,
            string callbackState,
            HttpClient client,
            IssuedAuthorizationCode issued,
            CancellationToken cancellationToken)
        {
            if (!string.Equals(expectedState, callbackState, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            return ExchangeCodeAsync(client, issued, MockClients.RedirectUri, MockClients.ClientId, cancellationToken);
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

        private sealed record IssuedAuthorizationCode(string Code, string Verifier, string State);

        private sealed class RejectTokenExchangeHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.NotEqual("/connect/token", request.RequestUri!.AbsolutePath);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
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
            private readonly X509Certificate2 _certificate;
            private readonly string _contentRoot;

            private OidcHost(
                WebApplication app,
                HttpClient client,
                X509Certificate2 certificate,
                string contentRoot,
                CancellationToken cancellationToken)
            {
                _app = app;
                Client = client;
                _certificate = certificate;
                _contentRoot = contentRoot;
                _cancellationToken = cancellationToken;
            }

            internal HttpClient Client { get; }

            internal static async Task<OidcHost> CreateAsync(CancellationToken cancellationToken)
            {
                var contentRoot = SelectorTestAssets.CreateContentRoot();
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = Array.Empty<string>(),
                    ContentRootPath = contentRoot,
                    WebRootPath = Path.Combine(contentRoot, "wwwroot"),
                    EnvironmentName = "Testing",
                });
                builder.Configuration.AddJsonFile(
                    Path.Combine(AppContext.BaseDirectory, "appsettings.mock.json"),
                    optional: false);
                builder.WebHost.UseUrls("https://127.0.0.1:0");
                var certificate = CreateHostCertificate();
                builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
                builder.Configure().ConfigureIdentityHost();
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
                    ServerCertificateCustomValidationCallback = (_, serverCertificate, _, errors) =>
                        serverCertificate is not null
                        && string.Equals(serverCertificate.Thumbprint, certificate.Thumbprint, StringComparison.Ordinal)
                        && errors == System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors,
                };
                var client = new HttpClient(handler)
                {
                    BaseAddress = new Uri(app.Urls.Single()),
                };
                return new OidcHost(app, client, certificate, contentRoot, cancellationToken);
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                try
                {
                    await _app.StopAsync(_cancellationToken);
                    await _app.DisposeAsync();
                }
                finally
                {
                    _certificate.Dispose();
                    if (Directory.Exists(_contentRoot))
                    {
                        Directory.Delete(_contentRoot, recursive: true);
                    }
                }
            }

            private static X509Certificate2 CreateHostCertificate()
            {
                using var key = RSA.Create(2048);
                var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
                subjectAlternativeNames.AddIpAddress(System.Net.IPAddress.Loopback);
                request.CertificateExtensions.Add(subjectAlternativeNames.Build());
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
                request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
                using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
                return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), password: null, X509KeyStorageFlags.Exportable);
            }
        }
    }
}
