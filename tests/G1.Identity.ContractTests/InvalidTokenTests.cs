using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using G1.Identity.Mock;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba que los tokens caducados, revocados, con firma inválida, sin firma,
    /// con emisor incorrecto o con audiencia incorrecta son rechazados (T034/US3).
    /// </summary>
    public sealed class InvalidTokenTests
    {
        private const string MePath = @"/api/v1/identity/me";
        private const string WrongIssuer = @"https://wrong-issuer.example.test/";

        [Theory]
        [InlineData("token.expired")]
        [InlineData("token.revoked")]
        [InlineData("token.invalid-signature")]
        [InlineData("token.wrong-audience")]
        public async Task InvalidScenarioTokensAreRejectedByCurrentIdentity(string scenario)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);
            var tokens = await IssueTokensAsync(host.Client, scenario, cancellationToken);

            using var response = await GetCurrentIdentityAsync(host.Client, tokens.AccessToken, cancellationToken);

            await AssertSessionInvalidAsync(response, cancellationToken);
        }

        [Fact]
        public async Task AlgNoneTokenIsRejectedByCurrentIdentity()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);
            var header = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(@"{""alg"":""none"",""typ"":""at+jwt""}"));
            var payload = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["iss"] = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri,
                ["aud"] = "identity-api",
                ["sub"] = "usr_admin_club",
                ["sid"] = "ses_alg_none",
                ["scope"] = "openid profile identity.api",
                ["exp"] = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds(),
                ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            })));
            var unsignedToken = string.Concat(header, ".", payload, ".");

            using var response = await GetCurrentIdentityAsync(host.Client, unsignedToken, cancellationToken);

            await AssertSessionInvalidAsync(response, cancellationToken);
        }

        [Fact]
        public async Task WrongIssuerTokenSignedWithProviderKeyIsRejectedByCurrentIdentity()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);
            var tokens = await IssueTokensAsync(host.Client, null, cancellationToken);
            var signingCredentials = host.Services
                .GetRequiredService<IOptions<OpenIddictServerOptions>>()
                .Value
                .SigningCredentials
                .First();
            var wrongIssuerToken = ResignWithIssuer(tokens.AccessToken, WrongIssuer, signingCredentials);

            using var response = await GetCurrentIdentityAsync(host.Client, wrongIssuerToken, cancellationToken);

            await AssertSessionInvalidAsync(response, cancellationToken);
        }

        private static Task<TokenValidationTests.OidcHost> CreateHostAsync(CancellationToken cancellationToken) =>
            TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: new Dictionary<string, string?>
                {
                    ["Identity:Testing:EdgeCaseTokenClients:0"] = MockClients.ClientId,
                },
                mapCurrentIdentity: true);

        private static Task<HttpResponseMessage> GetCurrentIdentityAsync(
            HttpClient client,
            string accessToken,
            CancellationToken cancellationToken)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, MePath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return client.SendAsync(request, cancellationToken);
        }

        private static async Task AssertSessionInvalidAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.Unauthorized,
                cancellationToken);
            Assert.Equal(Constants.Headers.NoStore, Assert.Single(response.Headers.GetValues(Constants.Headers.CacheControl)));
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, problem.RootElement.GetProperty(@"code").GetString());
        }

        private static async Task<IssuedTokens> IssueTokensAsync(
            HttpClient client,
            string? scenario,
            CancellationToken cancellationToken)
        {
            var verifier = $"verificador-pkce-seguro-para-tokens-invalidos-{Guid.NewGuid():N}";
            var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20offline_access&nonce=invalid-token-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var selectorQuery = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var antiforgery = ExtractAttribute(
                await selectorPage.Content.ReadAsStringAsync(cancellationToken),
                "data-antiforgery");
            using var selection = await client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = selectorQuery["requestUri"].ToString(),
                    ["clientId"] = MockClients.ClientId,
                    ["personaKey"] = "admin.club",
                    ["__RequestVerificationToken"] = antiforgery,
                }),
                cancellationToken);
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
            var values = new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = MockClients.ClientId,
                ["code"] = code,
                ["redirect_uri"] = MockClients.RedirectUri,
                ["code_verifier"] = verifier,
            };
            if (scenario is not null)
            {
                values["mock_token_scenario"] = scenario;
            }

            using var tokenResponse = await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(values),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
            return new IssuedTokens(tokens.RootElement.GetProperty("access_token").GetString()!);
        }

        private static string ResignWithIssuer(
            string token,
            string issuer,
            SigningCredentials signingCredentials)
        {
            var parts = token.Split('.');
            Assert.Equal(3, parts.Length);
            var payload = JsonNode.Parse(WebEncoders.Base64UrlDecode(parts[1]))!.AsObject();
            var issuedAt = DateTimeOffset.FromUnixTimeSeconds(payload["iat"]!.GetValue<long>()).UtcDateTime;
            var expires = DateTimeOffset.FromUnixTimeSeconds(payload["exp"]!.GetValue<long>()).UtcDateTime;
            var audience = payload["aud"]!.GetValue<string>();
            var claims = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (name, value) in payload)
            {
                if (name is "iss" or "aud" or "iat" or "exp" or "nbf")
                {
                    continue;
                }

                claims[name] = value switch
                {
                    JsonArray array => array.Select(item => item!.GetValue<string>()).ToArray(),
                    JsonValue scalar when scalar.TryGetValue<string>(out var text) => text,
                    JsonValue scalar when scalar.TryGetValue<long>(out var number) => number,
                    JsonValue scalar when scalar.TryGetValue<bool>(out var flag) => flag,
                    _ => value?.ToJsonString() ?? string.Empty,
                };
            }

            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                IssuedAt = issuedAt,
                NotBefore = issuedAt,
                Expires = expires,
                Claims = claims,
                SigningCredentials = signingCredentials,
            });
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

        private sealed record IssuedTokens(string AccessToken);
    }
}
