using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba el flujo Client Credentials y la matriz de permisos de servicio.
    /// </summary>
    public sealed class ServiceClientCredentialsTests
    {
        private const string G3ServiceSecret = "test-only-g3-client-credentials-secret";
        private const string G4ServiceSecret = "test-only-g4-client-credentials-secret";

        private static readonly IReadOnlyDictionary<string, string?> ServiceSecrets =
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [@"Identity:IntegrationClients:ServiceClients:0:ClientSecret"] =
                    G3ServiceSecret,
                [@"Identity:IntegrationClients:ServiceClients:1:ClientSecret"] =
                    G4ServiceSecret,
            };

        [Theory]
        [InlineData(
            IntegrationClients.G3ServiceClientId,
            IntegrationClients.IdentityApiScope,
            IntegrationClients.IdentityApiAudience,
            IntegrationClients.IdentityUsersVerifyPermission)]
        [InlineData(
            IntegrationClients.G4ServiceClientId,
            IntegrationClients.IdentityApiScope,
            IntegrationClients.IdentityApiAudience,
            IntegrationClients.IdentityContactsReadPermission)]
        [InlineData(
            IntegrationClients.G4ServiceClientId,
            IntegrationClients.DeportivaApiScope,
            IntegrationClients.DeportivaApiAudience,
            IntegrationClients.DeportivaScopeReadPermission + "," + IntegrationClients.DeportivaIntegrationReadPermission)]
        [InlineData(
            IntegrationClients.G4ServiceClientId,
            IntegrationClients.SociosApiScope,
            IntegrationClients.SociosApiAudience,
            IntegrationClients.SociosQuotaStatusReadPermission + ","
                + IntegrationClients.SociosEventsReadPermission + ","
                + IntegrationClients.SociosRecipientsResolvePermission)]
        public async Task ClientCredentialsEmitsOnlyAudiencePermissions(
            string clientId,
            string scope,
            string audience,
            string expectedPermissions)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: ServiceSecrets);
            using var response = await RequestTokenAsync(
                host.Client,
                clientId,
                GetSecret(clientId),
                scope,
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var tokens = JsonDocument.Parse(body);
            Assert.False(tokens.RootElement.TryGetProperty("id_token", out _));
            Assert.False(tokens.RootElement.TryGetProperty("refresh_token", out _));
            Assert.Equal("Bearer", tokens.RootElement.GetProperty("token_type").GetString());

            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var signingKeys = await GetSigningKeysAsync(host.Client, cancellationToken);
            var access = await TokenValidationTests.ValidateTokenAsync(
                tokens.RootElement.GetProperty("access_token").GetString()!,
                issuer,
                audience,
                signingKeys);

            Assert.Equal(audience, Assert.Single(access.Audiences));
            Assert.Equal(clientId, access.Subject);
            Assert.Contains(
                scope,
                string.Join(' ', access.Claims
                    .Where(claim => string.Equals(claim.Type, "scope", StringComparison.Ordinal))
                    .Select(claim => claim.Value)),
                StringComparison.Ordinal);

            var permissions = access.Claims
                .Where(claim => string.Equals(claim.Type, "permissions", StringComparison.Ordinal))
                .Select(claim => claim.Value)
                .OrderBy(permission => permission, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(
                expectedPermissions.Split(',').OrderBy(permission => permission, StringComparer.Ordinal),
                permissions);

            Assert.DoesNotContain(access.Claims, claim => claim.Type == "sid");
            Assert.DoesNotContain(access.Claims, claim => claim.Type is "role" or "roles");
            Assert.DoesNotContain(access.Claims, claim => claim.Type == "name");
            Assert.DoesNotContain(access.Claims, claim => claim.Type == "email");
            Assert.DoesNotContain(access.Claims, claim => claim.Type == "auth_time");
            Assert.NotNull(access.Claims.SingleOrDefault(claim => claim.Type == "jti"));
        }

        [Theory]
        [InlineData(IntegrationClients.G3ServiceClientId, "socios.api")]
        [InlineData(IntegrationClients.G4ServiceClientId, "g4.api")]
        [InlineData(IntegrationClients.G4ServiceClientId, "identity.api deportiva.api")]
        [InlineData(IntegrationClients.G4ServiceClientId, "openid identity.api")]
        public async Task ClientCredentialsRejectsUnauthorizedAndMultipleScopes(
            string clientId,
            string scope)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: ServiceSecrets);
            using var response = await RequestTokenAsync(
                host.Client,
                clientId,
                GetSecret(clientId),
                scope,
                cancellationToken);

            Assert.False(response.IsSuccessStatusCode);
        }

        [Fact]
        public async Task ClientCredentialsRejectsWrongSecret()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: ServiceSecrets);
            using var response = await RequestTokenAsync(
                host.Client,
                IntegrationClients.G3ServiceClientId,
                "wrong-service-secret",
                IntegrationClients.IdentityApiScope,
                cancellationToken);

            Assert.False(response.IsSuccessStatusCode);
        }

        [Theory]
        [InlineData(IntegrationClients.G2WebClientId)]
        [InlineData(IntegrationClients.G3WebClientId)]
        [InlineData(MockClients.ClientId)]
        public async Task ClientCredentialsRejectsWebClients(string clientId)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configuration: ServiceSecrets);
            using var response = await RequestTokenAsync(
                host.Client,
                clientId,
                null,
                IntegrationClients.IdentityApiScope,
                cancellationToken);

            Assert.False(response.IsSuccessStatusCode);
        }

        private static string GetSecret(string clientId) =>
            string.Equals(
                clientId,
                IntegrationClients.G3ServiceClientId,
                StringComparison.Ordinal)
                ? G3ServiceSecret
                : G4ServiceSecret;

        private static async Task<HttpResponseMessage> RequestTokenAsync(
            HttpClient client,
            string clientId,
            string? clientSecret,
            string scope,
            CancellationToken cancellationToken)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["scope"] = scope,
            };
            if (!string.IsNullOrWhiteSpace(clientSecret))
            {
                fields["client_secret"] = clientSecret;
            }

            return await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(fields),
                cancellationToken);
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
    }
}
