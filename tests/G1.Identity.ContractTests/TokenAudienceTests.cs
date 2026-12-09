using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba las audiencias provisionales de G1 sin asumir audiencias definitivas para otros módulos.
    /// </summary>
    public sealed class TokenAudienceTests
    {
        [Fact]
        public async Task AccessAndIdentityTokensUseTheirContractualAudiences()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensAsync(host.Client, cancellationToken);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var signingKeys = await GetSigningKeysAsync(host.Client, cancellationToken);

            var access = await TokenValidationTests.ValidateTokenAsync(tokens.AccessToken, issuer, "identity-api", signingKeys);
            var identity = await TokenValidationTests.ValidateTokenAsync(tokens.IdToken, issuer, MockClients.ClientId, signingKeys);

            Assert.Equal("identity-api", Assert.Single(access.Audiences));
            Assert.Equal(MockClients.ClientId, Assert.Single(identity.Audiences));
        }

        [Fact]
        public async Task ConsumerWithDifferentAudienceRejectsValidlySignedAccessToken()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensAsync(host.Client, cancellationToken);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var signingKeys = await GetSigningKeysAsync(host.Client, cancellationToken);

            var result = await new JsonWebTokenHandler().ValidateTokenAsync(
                tokens.AccessToken,
                new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = "test-consumer-api",
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKeys = signingKeys,
                    ClockSkew = TimeSpan.FromMinutes(2),
                });

            Assert.False(result.IsValid);
        }

        internal static async Task<(string AccessToken, string IdToken)> IssueTokensAsync(HttpClient client, CancellationToken cancellationToken)
        {
            const string verifier = "verificador-pkce-seguro-para-audiencia-123456789";
            var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20identity.api&nonce=audience-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var antiforgery = ExtractAttribute(await selectorPage.Content.ReadAsStringAsync(cancellationToken), "data-antiforgery");
            using var selection = await client.PostAsync("/identity/select-persona", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["requestUri"] = query["requestUri"].ToString(),
                ["clientId"] = MockClients.ClientId,
                ["personaKey"] = "admin.club",
                ["__RequestVerificationToken"] = antiforgery,
            }), cancellationToken);
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
            using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = MockClients.ClientId,
                ["code"] = code,
                ["redirect_uri"] = MockClients.RedirectUri,
                ["code_verifier"] = verifier,
            }), cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return (
                document.RootElement.GetProperty("access_token").GetString()!,
                document.RootElement.GetProperty("id_token").GetString()!);
        }

        private static async Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(HttpClient client, CancellationToken cancellationToken)
        {
            using var discoveryResponse = await client.GetAsync("/.well-known/openid-configuration", cancellationToken);
            using var discovery = JsonDocument.Parse(await discoveryResponse.Content.ReadAsStringAsync(cancellationToken));
            using var jwksResponse = await client.GetAsync(discovery.RootElement.GetProperty("jwks_uri").GetString(), cancellationToken);
            return new JsonWebKeySet(await jwksResponse.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys().ToArray();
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
    }
}
