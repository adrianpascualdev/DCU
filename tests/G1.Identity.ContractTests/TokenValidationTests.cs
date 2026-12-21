using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;
using OpenIddict.Validation;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Verifica el canje real de Authorization Code emitido por OpenIddict.
    /// </summary>
    public sealed class TokenValidationTests
    {
        /// <summary>
        /// Completa el selector protegido, canjea el código PKCE y valida los tokens emitidos.
        /// </summary>
        [Fact]
        public async Task AuthorizationCodeWithS256EmitsValidatedAccessAndIdTokensAndUserInfo()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var verifier = "verificador-pkce-seguro-para-pruebas-123456789";
            var state = "estado-prueba";
            var nonce = "nonce-prueba";
            var challenge = CreateS256Challenge(verifier);

            using var authorize = await host.Client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20profile%20email%20identity.api%20offline_access&state={state}&nonce={nonce}&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            var cachedRequest = authorize.Headers.Location!.OriginalString;

            using var selectorRedirect = await host.Client.GetAsync(cachedRequest, cancellationToken);
            var selector = new Uri(host.Client.BaseAddress!, selectorRedirect.Headers.Location!);
            var selectorQuery = QueryHelpers.ParseQuery(selector.Query);

            using var selectorPage = await host.Client.GetAsync(selector.PathAndQuery, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, selectorPage.StatusCode);
            var page = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = ExtractAttribute(page, "data-antiforgery");

            using var selection = await host.Client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = selectorQuery["requestUri"].ToString(),
                    ["clientId"] = MockClients.ClientId,
                    ["personaKey"] = "admin.club",
                    ["__RequestVerificationToken"] = antiforgery,
                }),
                cancellationToken);

            Assert.Equal(HttpStatusCode.SeeOther, selection.StatusCode);
            Assert.Contains("__Host-g1.session", selection.Headers.GetValues("Set-Cookie").Single(), StringComparison.Ordinal);

            using var resumedAuthorization = await host.Client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, resumedAuthorization.StatusCode);
            var callback = resumedAuthorization.Headers.Location!;
            Assert.Equal(MockClients.RedirectUri, callback.GetLeftPart(UriPartial.Path));
            var callbackQuery = QueryHelpers.ParseQuery(callback.Query);
            Assert.Equal(state, callbackQuery["state"].ToString());
            var code = callbackQuery["code"].ToString();
            Assert.False(string.IsNullOrWhiteSpace(code));

            using var tokenResponse = await host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = MockClients.ClientId,
                    ["code"] = code,
                    ["redirect_uri"] = MockClients.RedirectUri,
                    ["code_verifier"] = verifier,
                }),
                cancellationToken);

            Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                tokenResponse,
                "/connect/token",
                "post",
                HttpStatusCode.OK,
                cancellationToken,
                validateHeaders: true);
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
            var accessToken = tokens.RootElement.GetProperty("access_token").GetString();
            var idToken = tokens.RootElement.GetProperty("id_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(accessToken));
            Assert.False(string.IsNullOrWhiteSpace(idToken));
            Assert.True(tokens.RootElement.TryGetProperty("refresh_token", out var refreshToken));
            Assert.False(string.IsNullOrWhiteSpace(refreshToken.GetString()));
            Assert.Equal("Bearer", tokens.RootElement.GetProperty("token_type").GetString());
            Assert.Contains("identity.api", tokens.RootElement.GetProperty("scope").GetString(), StringComparison.Ordinal);
            Assert.Contains("offline_access", tokens.RootElement.GetProperty("scope").GetString(), StringComparison.Ordinal);

            var configuredIssuer = host.Configuration["Identity:Issuer"];
            Assert.False(string.IsNullOrWhiteSpace(configuredIssuer));
            var issuer = new Uri(configuredIssuer, UriKind.Absolute).AbsoluteUri;
            using var discoveryResponse = await host.Client.GetAsync("/.well-known/openid-configuration", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, discoveryResponse.StatusCode);
            using var discovery = JsonDocument.Parse(await discoveryResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(issuer, discovery.RootElement.GetProperty("issuer").GetString());
            var jwksUri = discovery.RootElement.GetProperty("jwks_uri").GetString();
            Assert.False(string.IsNullOrWhiteSpace(jwksUri));
            using var jwksResponse = await host.Client.GetAsync(jwksUri, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, jwksResponse.StatusCode);
            var signingKeys = new JsonWebKeySet(await jwksResponse.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys();
            var access = await ValidateTokenAsync(accessToken, issuer, "identity-api", signingKeys);
            var identity = await ValidateTokenAsync(idToken, issuer, MockClients.ClientId, signingKeys);

            Assert.Equal(issuer, access.Issuer);
            Assert.Contains("identity-api", access.Audiences);
            Assert.Equal("usr_admin_club", access.Subject);
            Assert.NotNull(access.Claims.SingleOrDefault(claim => claim.Type == "sid"));
            Assert.NotNull(access.Claims.SingleOrDefault(claim => claim.Type == "jti"));
            Assert.Contains(access.Claims, claim => claim.Type == "role" && claim.Value == "club_admin");
            Assert.Contains(access.Claims, claim => claim.Type == "permissions" && claim.Value == "identity.admin");
            Assert.Equal("admin@mock.g1.com", access.Claims.Single(claim => claim.Type == "email").Value);
            Assert.Equal("true", access.Claims.Single(claim => claim.Type == "email_verified").Value);
            Assert.Equal("true", access.Claims.Single(claim => claim.Type == "phone_verified").Value);
            Assert.DoesNotContain(access.Claims, claim => claim.Type == "phone_number_verified");
            Assert.Equal(MockClients.ClientId, Assert.Single(identity.Audiences));
            Assert.Equal(nonce, identity.Claims.Single(claim => claim.Type == "nonce").Value);
            Assert.NotNull(identity.Claims.SingleOrDefault(claim => claim.Type == "auth_time"));
            Assert.NotNull(identity.Claims.SingleOrDefault(claim => claim.Type == "sid"));
            Assert.Equal("admin@mock.g1.com", identity.Claims.Single(claim => claim.Type == "email").Value);
            Assert.Equal("true", identity.Claims.Single(claim => claim.Type == "email_verified").Value);

            using var userInfoRequest = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            userInfoRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var userInfoResponse = await host.Client.SendAsync(userInfoRequest, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, userInfoResponse.StatusCode);
            using var userInfo = JsonDocument.Parse(await userInfoResponse.Content.ReadAsStringAsync(cancellationToken));
            var userInfoRoot = userInfo.RootElement;
            Assert.Equal(JsonValueKind.String, userInfoRoot.GetProperty("sub").ValueKind);
            Assert.Equal("usr_admin_club", userInfoRoot.GetProperty("sub").GetString());
            Assert.Equal(JsonValueKind.String, userInfoRoot.GetProperty("name").ValueKind);
            Assert.Equal("Admin G1", userInfoRoot.GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.String, userInfoRoot.GetProperty("email").ValueKind);
            Assert.Equal("admin@mock.g1.com", userInfoRoot.GetProperty("email").GetString());
            var emailVerified = userInfoRoot.GetProperty("email_verified");
            Assert.Equal(JsonValueKind.True, emailVerified.ValueKind);
            Assert.True(emailVerified.GetBoolean());
            Assert.False(userInfoRoot.TryGetProperty("phone_verified", out _));
            Assert.False(userInfoRoot.TryGetProperty("phone_number_verified", out _));
        }

        [Theory]
        [InlineData("openid profile identity.api", false)]
        [InlineData("openid profile email identity.api", true)]
        public async Task EmailScopeControlsEmailClaimsAndUserInfoReturnsJsonBoolean(string scopes, bool includesEmail)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensForScopesAsync(host.Client, scopes, cancellationToken);
            var tokenScopes = scopes.Split(' ');
            if (includesEmail)
            {
                Assert.Contains("email", tokenScopes);
            }
            else
            {
                Assert.DoesNotContain("email", tokenScopes);
            }

            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var signingKeys = await GetSigningKeysAsync(host.Client, cancellationToken);
            var access = await ValidateTokenAsync(
                tokens.AccessToken,
                issuer,
                IntegrationClients.IdentityApiAudience,
                signingKeys);
            var identity = await ValidateTokenAsync(
                tokens.IdToken,
                issuer,
                MockClients.ClientId,
                signingKeys);
            Assert.Equal("usr_admin_club", access.Subject);
            Assert.Equal("usr_admin_club", identity.Subject);
            Assert.Contains(access.Claims, claim => claim.Type == "sid");
            Assert.Contains(access.Claims, claim => claim.Type == "role");
            Assert.Contains(access.Claims, claim => claim.Type == "permissions");
            Assert.Contains(identity.Claims, claim => claim.Type == "nonce");
            Assert.Contains(identity.Claims, claim => claim.Type == "auth_time");
            if (includesEmail)
            {
                Assert.Equal("admin@mock.g1.com", access.Claims.Single(claim => claim.Type == "email").Value);
                Assert.Equal("true", access.Claims.Single(claim => claim.Type == "email_verified").Value);
                Assert.Equal("admin@mock.g1.com", identity.Claims.Single(claim => claim.Type == "email").Value);
                Assert.Equal("true", identity.Claims.Single(claim => claim.Type == "email_verified").Value);
            }
            else
            {
                Assert.DoesNotContain(access.Claims, claim => claim.Type is "email" or "email_verified");
                Assert.DoesNotContain(identity.Claims, claim => claim.Type is "email" or "email_verified");
            }

            using var userInfoRequest = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            userInfoRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using var userInfoResponse = await host.Client.SendAsync(userInfoRequest, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, userInfoResponse.StatusCode);
            using var userInfo = JsonDocument.Parse(await userInfoResponse.Content.ReadAsStringAsync(cancellationToken));
            var root = userInfo.RootElement;
            Assert.Equal(JsonValueKind.String, root.GetProperty("sub").ValueKind);
            Assert.Equal("usr_admin_club", root.GetProperty("sub").GetString());
            Assert.Equal(JsonValueKind.String, root.GetProperty("name").ValueKind);
            Assert.Equal("Admin G1", root.GetProperty("name").GetString());
            if (includesEmail)
            {
                Assert.Equal(JsonValueKind.String, root.GetProperty("email").ValueKind);
                Assert.Equal("admin@mock.g1.com", root.GetProperty("email").GetString());
                Assert.Equal(JsonValueKind.True, root.GetProperty("email_verified").ValueKind);
                Assert.True(root.GetProperty("email_verified").GetBoolean());
            }
            else
            {
                Assert.False(root.TryGetProperty("email", out _));
                Assert.False(root.TryGetProperty("email_verified", out _));
            }
        }

        [Fact]
        public async Task UserInfoGetAndPostMatchTheContractWithoutRoles()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensForScopesAsync(
                host.Client,
                "openid profile email identity.api",
                cancellationToken);

            using var getRequest = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            getRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using var getResponse = await host.Client.SendAsync(getRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                getResponse,
                "/connect/userinfo",
                "get",
                HttpStatusCode.OK,
                cancellationToken,
                validateHeaders: true);
            using var getBody = JsonDocument.Parse(await getResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.False(getBody.RootElement.TryGetProperty("roles", out _));

            using var postRequest = new HttpRequestMessage(HttpMethod.Post, "/connect/userinfo")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>()),
            };
            postRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using var postResponse = await host.Client.SendAsync(postRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                postResponse,
                "/connect/userinfo",
                "post",
                HttpStatusCode.OK,
                cancellationToken,
                validateHeaders: true);
            using var postBody = JsonDocument.Parse(await postResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.False(postBody.RootElement.TryGetProperty("roles", out _));
            Assert.Equal(getBody.RootElement.GetRawText(), postBody.RootElement.GetRawText());

            using var invalidGetRequest = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            invalidGetRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "invalid-token");
            using var invalidGetResponse = await host.Client.SendAsync(invalidGetRequest, cancellationToken);
            Assert.Empty(await invalidGetResponse.Content.ReadAsByteArrayAsync(cancellationToken));
            Assert.NotEmpty(invalidGetResponse.Headers.WwwAuthenticate);
            await ContractResponseAssertions.MatchesAsync(
                invalidGetResponse,
                "/connect/userinfo",
                "get",
                HttpStatusCode.Unauthorized,
                cancellationToken,
                validateHeaders: true);

            using var invalidPostRequest = new HttpRequestMessage(HttpMethod.Post, "/connect/userinfo")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>()),
            };
            invalidPostRequest.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "invalid-token");
            using var invalidPostResponse = await host.Client.SendAsync(invalidPostRequest, cancellationToken);
            Assert.Empty(await invalidPostResponse.Content.ReadAsByteArrayAsync(cancellationToken));
            Assert.NotEmpty(invalidPostResponse.Headers.WwwAuthenticate);
            await ContractResponseAssertions.MatchesAsync(
                invalidPostResponse,
                "/connect/userinfo",
                "post",
                HttpStatusCode.Unauthorized,
                cancellationToken,
                validateHeaders: true);
        }

        [Fact]
        public async Task UserInfoSerializesFalseEmailVerifiedAsBoolean()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensForScopesAsync(
                host.Client,
                "openid profile email identity.api",
                cancellationToken,
                "user.unverified");

            using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using var response = await host.Client.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var userInfo = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = userInfo.RootElement;
            Assert.Equal(JsonValueKind.String, root.GetProperty("sub").ValueKind);
            Assert.Equal("usr_unverified_email", root.GetProperty("sub").GetString());
            Assert.Equal(JsonValueKind.String, root.GetProperty("name").ValueKind);
            Assert.Equal("Usuario Email Pendiente", root.GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.String, root.GetProperty("email").ValueKind);
            Assert.Equal("unverified.email@mock.g1.com", root.GetProperty("email").GetString());
            Assert.Equal(JsonValueKind.False, root.GetProperty("email_verified").ValueKind);
            Assert.False(root.GetProperty("email_verified").GetBoolean());
        }

        [Fact]
        public async Task AuthorityConfigurationIsConsistentAcrossOptionsDiscoveryAndTokens()
        {
            const string authority = "https://authority.example.test";
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    [@"Identity:Issuer"] = null,
                    [@"Identity:Authority"] = authority,
                });

            var expectedIssuer = new Uri(authority);
            var mock = host.Services.GetRequiredService<IOptions<MockOptions>>().Value;
            var server = host.Services.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;
            var validation = host.Services.GetRequiredService<IOptions<OpenIddictValidationOptions>>().Value;
            Assert.Equal(expectedIssuer, mock.Issuer);
            Assert.Equal(expectedIssuer, server.Issuer);
            Assert.Equal(expectedIssuer, validation.Issuer);

            using var response = await host.Client.GetAsync("/.well-known/openid-configuration", cancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var discovery = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(expectedIssuer.AbsoluteUri, discovery.RootElement.GetProperty("issuer").GetString());

            var tokens = await TokenAudienceTests.IssueTokensAsync(host.Client, cancellationToken);
            Assert.Equal(expectedIssuer.AbsoluteUri, new JsonWebToken(tokens.AccessToken).Issuer);
            Assert.Equal(expectedIssuer.AbsoluteUri, new JsonWebToken(tokens.IdToken).Issuer);
        }

        internal static async Task<JsonWebToken> ValidateTokenAsync(
            string token,
            string issuer,
            string audience,
            IEnumerable<SecurityKey> signingKeys)
        {
            var result = await new JsonWebTokenHandler().ValidateTokenAsync(
                token,
                new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKeys = signingKeys,
                    ClockSkew = TimeSpan.FromMinutes(2),
                });

            Assert.True(result.IsValid, result.Exception?.ToString());
            return Assert.IsType<JsonWebToken>(result.SecurityToken);
        }

        internal static string CreateS256Challenge(string verifier)
        {
            return WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        }

        private static async Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(
            HttpClient client,
            CancellationToken cancellationToken)
        {
            using var discoveryResponse = await client.GetAsync(
                "/.well-known/openid-configuration",
                cancellationToken);
            using var discovery = JsonDocument.Parse(
                await discoveryResponse.Content.ReadAsStringAsync(cancellationToken));
            using var jwksResponse = await client.GetAsync(
                discovery.RootElement.GetProperty("jwks_uri").GetString(),
                cancellationToken);
            return new JsonWebKeySet(
                await jwksResponse.Content.ReadAsStringAsync(cancellationToken))
                .GetSigningKeys()
                .ToArray();
        }

        private static async Task<(string AccessToken, string IdToken)> IssueTokensForScopesAsync(
            HttpClient client,
            string scopes,
            CancellationToken cancellationToken,
            string personaKey = "admin.club")
        {
            const string verifier = "verificador-pkce-seguro-para-scopes-123456789012345";
            var challenge = CreateS256Challenge(verifier);
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope={Uri.EscapeDataString(scopes)}&state=scopes-state&nonce=scopes-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, selectorPage.StatusCode);
            var page = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            var antiforgery = ExtractAttribute(page, "data-antiforgery");
            using var selection = await client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = query["requestUri"].ToString(),
                    ["clientId"] = MockClients.ClientId,
                    ["personaKey"] = personaKey,
                    ["__RequestVerificationToken"] = antiforgery,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, selection.StatusCode);
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
            using var tokenResponse = await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = MockClients.ClientId,
                    ["code"] = code,
                    ["redirect_uri"] = MockClients.RedirectUri,
                    ["code_verifier"] = verifier,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
            return (
                tokens.RootElement.GetProperty("access_token").GetString()!,
                tokens.RootElement.GetProperty("id_token").GetString()!);
        }

        private static JsonElement ReadJwtPayload(string token)
        {
            var parts = token.Split('.');
            Assert.Equal(3, parts.Length);
            return JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1])).RootElement.Clone();
        }

        private static string ExtractAttribute(string html, string attribute)
        {
            var marker = $"{attribute}=\"";
            var start = html.IndexOf(marker, StringComparison.Ordinal);
            if (start >= 0)
            {
                start += marker.Length;
                var end = html.IndexOf('"', start);
                Assert.NotEqual(-1, end);
                return System.Net.WebUtility.HtmlDecode(html[start..end]);
            }

            marker = $"{attribute}='";
            start = html.IndexOf(marker, StringComparison.Ordinal);
            Assert.NotEqual(-1, start);
            start += marker.Length;
            var singleQuoteEnd = html.IndexOf('\'', start);
            Assert.NotEqual(-1, singleQuoteEnd);
            return System.Net.WebUtility.HtmlDecode(html[start..singleQuoteEnd]);
        }

        internal sealed class OidcHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly CancellationToken _cancellationToken;
            private readonly X509Certificate2 _certificate;
            private readonly string _contentRoot;

            private OidcHost(
                WebApplication app,
                HttpClient client,
                IConfiguration configuration,
                X509Certificate2 certificate,
                string contentRoot,
                CancellationToken cancellationToken)
            {
                _app = app;
                Client = client;
                Configuration = configuration;
                _certificate = certificate;
                _contentRoot = contentRoot;
                _cancellationToken = cancellationToken;
            }

            internal HttpClient Client { get; }

            internal IConfiguration Configuration { get; }

            internal IServiceProvider Services => _app.Services;

            internal HttpClient CreateClient(CookieContainer? cookieContainer = null)
            {
                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    CookieContainer = cookieContainer ?? new CookieContainer(),
                    ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
                        IsTrustedHostCertificate(_certificate, certificate, errors),
                };
                return new HttpClient(handler)
                {
                    BaseAddress = new Uri(_app.Urls.Single()),
                };
            }

            internal static async Task<OidcHost> CreateAsync(
                CancellationToken cancellationToken,
                TimeProvider? timeProvider = null,
                Action<IServiceCollection>? configureServices = null,
                IReadOnlyDictionary<string, string?>? configuration = null,
                string environmentName = "Testing",
                bool mapCurrentIdentity = false,
                bool mapMockPersonas = false)
            {
                var contentRoot = SelectorTestAssets.CreateContentRoot();
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    Args = Array.Empty<string>(),
                    ContentRootPath = contentRoot,
                    WebRootPath = Path.Combine(contentRoot, "wwwroot"),
                    EnvironmentName = environmentName,
                });
                builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.mock.json"), optional: false);
                if (string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase))
                {
                    builder.Configuration.AddJsonFile(
                        Path.Combine(AppContext.BaseDirectory, "integrationclients.testing.json"),
                        optional: false);
                }
                else if (string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase))
                {
                    builder.Configuration.AddJsonFile(
                        Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json"),
                        optional: false);
                }

                if (configuration is not null)
                {
                    builder.Configuration.AddInMemoryCollection(configuration);
                }
                builder.WebHost.UseUrls("https://127.0.0.1:0");
                var certificate = CreateHostCertificate();
                builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
                // El host de pruebas usa la misma composición de autenticación que el host real:
                // cookie, persona mock y G1.Smart con validación OpenIddict para Bearer.
                builder.Configure().ConfigureIdentityHost().AddIdentityHostAuthentication();
                if (timeProvider is not null)
                {
                    builder.Services.RemoveAll<TimeProvider>();
                    builder.Services.AddSingleton(timeProvider);
                }

                configureServices?.Invoke(builder.Services);

                var app = builder.Build();
                (await app.UseMiddlewaresAsync(cancellationToken)).UseRegisterEndpointDefinitions();
                if (mapCurrentIdentity)
                {
                    app.MapIdentityEndpoints();
                }

                if (mapMockPersonas)
                {
                    app.MapMockPersonaEndpoints();
                }

                await app.StartAsync(cancellationToken);

                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    CookieContainer = new CookieContainer(),
                    ServerCertificateCustomValidationCallback = (_, serverCertificate, _, errors) =>
                        IsTrustedHostCertificate(certificate, serverCertificate, errors),
                };
                var client = new HttpClient(handler)
                {
                    BaseAddress = new Uri(app.Urls.Single()),
                };
                return new OidcHost(app, client, builder.Configuration, certificate, contentRoot, cancellationToken);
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

            private static bool IsTrustedHostCertificate(
                X509Certificate2 expectedCertificate,
                X509Certificate? certificate,
                SslPolicyErrors errors)
            {
                return certificate is not null
                    && string.Equals(certificate.GetCertHashString(), expectedCertificate.GetCertHashString(), StringComparison.Ordinal)
                    && errors == SslPolicyErrors.RemoteCertificateChainErrors;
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
