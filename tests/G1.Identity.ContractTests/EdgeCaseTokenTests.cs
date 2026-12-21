using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.ContractTests
{
    /// <summary>Comprueba escenarios de access token limitados a los hosts de prueba autorizados.</summary>
    public sealed class EdgeCaseTokenTests
    {
        [Theory]
        [InlineData("token.expired")]
        [InlineData("token.wrong-audience")]
        [InlineData("token.invalid-signature")]
        public async Task RequestedScenarioOnlyChangesTheAccessToken(string scenario)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            var tokens = await IssueTokensAsync(host.Client, scenario, cancellationToken);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var keys = await GetSigningKeysAsync(host.Client, cancellationToken);

            var idToken = await TokenValidationTests.ValidateTokenAsync(tokens.IdToken, issuer, MockClients.ClientId, keys);
            Assert.NotNull(idToken);
            Assert.False(string.IsNullOrWhiteSpace(tokens.RefreshToken));

            var accessResult = await ValidateAsync(tokens.AccessToken, issuer, "identity-api", keys, validateLifetime: scenario != "token.expired");
            if (scenario == "token.expired")
            {
                Assert.True(accessResult.IsValid);
                var expiredResult = await ValidateAsync(tokens.AccessToken, issuer, "identity-api", keys, validateLifetime: true);
                Assert.False(expiredResult.IsValid);
            }
            else if (scenario == "token.wrong-audience")
            {
                Assert.False(accessResult.IsValid);
                var audienceResult = await ValidateAsync(tokens.AccessToken, issuer, "mock-wrong-audience", keys, validateLifetime: true);
                Assert.True(audienceResult.IsValid);
            }
            else
            {
                Assert.False(accessResult.IsValid);
            }
        }

        [Fact]
        public async Task NormalTokenRequestIsUnaffected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            var tokens = await IssueTokensAsync(host.Client, null, cancellationToken);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var keys = await GetSigningKeysAsync(host.Client, cancellationToken);
            var access = await TokenValidationTests.ValidateTokenAsync(tokens.AccessToken, issuer, "identity-api", keys);
            Assert.NotNull(access);
        }

        [Fact]
        public async Task RevokedScenarioRevokesOnlyThePersistedAccessTokenAndIsRejectedByUserInfo()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            using var normalClient = host.CreateClient();
            var normal = await IssueTokensAsync(normalClient, null, cancellationToken);
            var revoked = await IssueTokensAsync(host.Client, "token.revoked", cancellationToken);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var keys = await GetSigningKeysAsync(host.Client, cancellationToken);

            // Un consumidor que solo consulta JWKS conserva la validez del JWT hasta que caduque.
            Assert.True((await ValidateAsync(revoked.AccessToken, issuer, "identity-api", keys, validateLifetime: true)).IsValid);
            Assert.NotNull(await TokenValidationTests.ValidateTokenAsync(revoked.IdToken, issuer, MockClients.ClientId, keys));
            Assert.False(string.IsNullOrWhiteSpace(revoked.RefreshToken));

            var tokenId = new JsonWebToken(revoked.AccessToken).GetClaim("oi_tkn_id")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(tokenId));
            var tokens = host.Services.GetRequiredService<IOpenIddictTokenManager>();
            var entry = await tokens.FindByIdAsync(tokenId!, cancellationToken);
            Assert.NotNull(entry);
            Assert.Equal(OpenIddictConstants.Statuses.Revoked, await tokens.GetStatusAsync(entry!, cancellationToken));

            await AssertUserInfoStatusAsync(host.Client, normal.AccessToken, HttpStatusCode.OK, cancellationToken);
            await AssertUserInfoStatusAsync(host.Client, revoked.AccessToken, HttpStatusCode.Unauthorized, cancellationToken, "invalid_token");
        }

        [Theory]
        [InlineData("unknown")]
        public async Task UnknownScenariosAreRejected(string scenario)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            using var response = await IssueTokenResponseAsync(host.Client, scenario, cancellationToken);
            await AssertOAuthErrorAsync(response, "invalid_request", cancellationToken);
        }

        [Fact]
        public async Task ScenarioIsRejectedForUnauthorizedClient()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var unauthorized = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    ["Identity:Testing:EdgeCaseTokenClients:0"] = "cli_not_authorized",
                });
            using var unauthorizedResponse = await IssueTokenResponseAsync(unauthorized.Client, "token.expired", cancellationToken);
            await AssertOAuthErrorAsync(unauthorizedResponse, "unauthorized_client", cancellationToken);

        }

        [Fact]
        public async Task ProductionHandlerRejectsScenarioForAllowlistedClient()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var scenario = new EdgeCaseTokenScenario();
            var environment = new TestWebHostEnvironment("Production");
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Identity:Testing:EdgeCaseTokenClients:0"] = MockClients.ClientId,
            }).Build();
            var handler = new ValidateEdgeCaseTokenScenarioHandler(scenario, environment, configuration);
            var transaction = new OpenIddictServerTransaction();
            transaction.Request = new OpenIddictRequest
            {
                GrantType = OpenIddictConstants.GrantTypes.AuthorizationCode,
                ClientId = MockClients.ClientId,
            };
            transaction.Request.SetParameter("mock_token_scenario", "token.expired");
            var context = new OpenIddictServerEvents.ValidateTokenRequestContext(transaction);

            await handler.HandleAsync(context);

            Assert.True(context.IsRejected);
            Assert.Equal(OpenIddictConstants.Errors.InvalidRequest, context.Error);
            Assert.Null(scenario.Value);
        }

        [Fact]
        public async Task RefreshGrantAndIncorrectPkceAreRejectedBeforeScenarioEmission()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            var normal = await IssueTokensAsync(host.Client, null, cancellationToken);
            using var refresh = await host.Client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = MockClients.ClientId,
                ["refresh_token"] = normal.RefreshToken,
                ["mock_token_scenario"] = "token.expired",
            }), cancellationToken);
            await AssertOAuthErrorAsync(refresh, "invalid_request", cancellationToken);

            await using var pkceHost = await CreateScenarioHostAsync(cancellationToken);
            using var wrongPkce = await IssueTokenResponseAsync(pkceHost.Client, "token.expired", cancellationToken, "wrong-verifier-123456789012345678901234567890123456789");
            await AssertOAuthErrorAsync(wrongPkce, "invalid_grant", cancellationToken);
        }

        [Fact]
        public async Task DuplicateScenarioParameterAndReusedCodeAreRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            var authorization = await StartAuthorizationAsync(host.Client, cancellationToken);
            using var duplicate = await host.Client.PostAsync("/connect/token", new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
            {
                new("grant_type", "authorization_code"), new("client_id", MockClients.ClientId),
                new("code", authorization.Code), new("redirect_uri", MockClients.RedirectUri), new("code_verifier", authorization.Verifier),
                new("mock_token_scenario", "token.expired"), new("mock_token_scenario", "token.wrong-audience"),
            }), cancellationToken);
            await AssertOAuthErrorAsync(duplicate, "invalid_request", cancellationToken);

            await using var reuseHost = await CreateScenarioHostAsync(cancellationToken);
            var reusableAuthorization = await StartAuthorizationAsync(reuseHost.Client, cancellationToken);
            using var first = await ExchangeAsync(reuseHost.Client, reusableAuthorization, "token.expired", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            using var reused = await ExchangeAsync(reuseHost.Client, reusableAuthorization, "token.expired", cancellationToken);
            await AssertOAuthErrorAsync(reused, "invalid_grant", cancellationToken);
        }

        [Fact]
        public async Task ConcurrentScenariosRemainIsolated()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateScenarioHostAsync(cancellationToken);
            using var firstClient = host.CreateClient();
            using var secondClient = host.CreateClient();
            var first = IssueTokensAsync(firstClient, "token.expired", cancellationToken);
            var second = IssueTokensAsync(secondClient, "token.wrong-audience", cancellationToken);
            await Task.WhenAll(first, second);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var keys = await GetSigningKeysAsync(host.Client, cancellationToken);
            var expired = await first;
            var wrongAudience = await second;

            Assert.True((await ValidateAsync(expired.AccessToken, issuer, "identity-api", keys, validateLifetime: false)).IsValid);
            Assert.False((await ValidateAsync(expired.AccessToken, issuer, "identity-api", keys, validateLifetime: true)).IsValid);
            Assert.True((await ValidateAsync(wrongAudience.AccessToken, issuer, "mock-wrong-audience", keys, validateLifetime: true)).IsValid);
            Assert.False((await ValidateAsync(wrongAudience.AccessToken, issuer, "identity-api", keys, validateLifetime: true)).IsValid);
        }

        private static Task<TokenValidationTests.OidcHost> CreateScenarioHostAsync(CancellationToken cancellationToken) =>
            TokenValidationTests.OidcHost.CreateAsync(cancellationToken, configuration: new Dictionary<string, string?>
            {
                ["Identity:Testing:EdgeCaseTokenClients:0"] = MockClients.ClientId,
            });

        private static async Task<IssuedTokens> IssueTokensAsync(HttpClient client, string? scenario, CancellationToken cancellationToken)
        {
            using var response = await IssueTokenResponseAsync(client, scenario, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return new IssuedTokens(
                tokens.RootElement.GetProperty("access_token").GetString()!,
                tokens.RootElement.GetProperty("id_token").GetString()!,
                tokens.RootElement.GetProperty("refresh_token").GetString()!);
        }

        private static async Task<HttpResponseMessage> IssueTokenResponseAsync(HttpClient client, string? scenario, CancellationToken cancellationToken, string? verifierOverride = null)
        {
            var authorization = await StartAuthorizationAsync(client, cancellationToken);
            return await ExchangeAsync(client, authorization, scenario, cancellationToken, verifierOverride);
        }

        private static async Task<AuthorizationCode> StartAuthorizationAsync(HttpClient client, CancellationToken cancellationToken)
        {
            var verifier = $"verificador-pkce-seguro-para-edge-cases-{Guid.NewGuid():N}";
            var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var authorize = await client.GetAsync($"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20offline_access&nonce=edge-nonce&code_challenge={challenge}&code_challenge_method=S256", cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var antiforgery = ExtractAttribute(await selectorPage.Content.ReadAsStringAsync(cancellationToken), "data-antiforgery");
            using var selection = await client.PostAsync("/identity/select-persona", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["requestUri"] = query["requestUri"].ToString(), ["clientId"] = MockClients.ClientId,
                ["personaKey"] = "admin.club", ["__RequestVerificationToken"] = antiforgery,
            }), cancellationToken);
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            return new AuthorizationCode(QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString(), verifier);
        }

        private static Task<HttpResponseMessage> ExchangeAsync(HttpClient client, AuthorizationCode authorization, string? scenario, CancellationToken cancellationToken, string? verifierOverride = null)
        {
            var values = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = MockClients.ClientId,
                ["code"] = authorization.Code,
                ["redirect_uri"] = MockClients.RedirectUri, ["code_verifier"] = verifierOverride ?? authorization.Verifier,
            };
            if (scenario is not null) values["mock_token_scenario"] = scenario;
            return client.PostAsync("/connect/token", new FormUrlEncodedContent(values), cancellationToken);
        }

        private static async Task<TokenValidationResult> ValidateAsync(string token, string issuer, string audience, IEnumerable<SecurityKey> keys, bool validateLifetime) =>
            await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = issuer, ValidateAudience = true, ValidAudience = audience,
                ValidateLifetime = validateLifetime, ValidateIssuerSigningKey = true, IssuerSigningKeys = keys,
                ClockSkew = TimeSpan.FromMinutes(2),
            });

        private static async Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(HttpClient client, CancellationToken cancellationToken)
        {
            using var discovery = await client.GetAsync("/.well-known/openid-configuration", cancellationToken);
            using var document = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(cancellationToken));
            var endpoint = new Uri(document.RootElement.GetProperty("jwks_uri").GetString()!, UriKind.Absolute);
            using var jwks = await client.GetAsync(endpoint.PathAndQuery, cancellationToken);
            return new JsonWebKeySet(await jwks.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys().ToArray();
        }

        private static async Task AssertOAuthErrorAsync(HttpResponseMessage response, string error, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(error, body.RootElement.GetProperty("error").GetString());
        }

        private static async Task AssertUserInfoStatusAsync(
            HttpClient client,
            string accessToken,
            HttpStatusCode expectedStatus,
            CancellationToken cancellationToken,
            string? expectedError = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await client.SendAsync(request, cancellationToken);
            Assert.Equal(expectedStatus, response.StatusCode);
            if (expectedError is not null)
            {
                Assert.Contains(
                    $"error=\"{expectedError}\"",
                    response.Headers.WwwAuthenticate.Single().ToString(),
                    StringComparison.Ordinal);
            }
        }

        private static string ExtractAttribute(string html, string attribute)
        {
            var marker = $"{attribute}=\""; var start = html.IndexOf(marker, StringComparison.Ordinal);
            Assert.NotEqual(-1, start); start += marker.Length; var end = html.IndexOf('"', start);
            Assert.NotEqual(-1, end); return System.Net.WebUtility.HtmlDecode(html[start..end]);
        }

        private sealed record IssuedTokens(string AccessToken, string IdToken, string RefreshToken);

        private sealed record AuthorizationCode(string Code, string Verifier);

        private sealed class TestWebHostEnvironment(string environmentName) : IWebHostEnvironment
        {
            public string ApplicationName { get; set; } = "ContractTests";
            public Microsoft.AspNetCore.Hosting.IWebHostEnvironment? WebHostEnvironment { get; set; }
            public string EnvironmentName { get; set; } = environmentName;
            public string WebRootPath { get; set; } = string.Empty;
            public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
            public string ContentRootPath { get; set; } = string.Empty;
            public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
        }
    }
}
