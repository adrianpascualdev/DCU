using System.Net;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba scopes, audiencias y restricciones de los clientes intergrupales.
    /// </summary>
    public sealed class IntegrationAuthorizationTests
    {
        private const string RedirectUri = "https://localhost:5173/auth/callback";

        [Theory]
        [InlineData(IntegrationClients.G2WebClientId, "deportiva.api", IntegrationClients.DeportivaApiAudience)]
        [InlineData(IntegrationClients.G3WebClientId, "socios.api", IntegrationClients.SociosApiAudience)]
        [InlineData(IntegrationClients.G3WebClientId, "identity.api", IntegrationClients.IdentityApiAudience)]
        [InlineData(IntegrationClients.G4WebClientId, "g4.api", IntegrationClients.G4ApiAudience)]
        [InlineData(IntegrationClients.G4WebClientId, "identity.api", IntegrationClients.IdentityApiAudience)]
        public async Task AuthorizationCodeUsesTheAudienceOfTheRequestedApi(
            string clientId,
            string apiScope,
            string expectedAudience)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensAsync(
                host.Client,
                clientId,
                $"openid profile {apiScope}",
                cancellationToken);

            using var document = JsonDocument.Parse(tokens);
            Assert.False(document.RootElement.TryGetProperty("refresh_token", out _));

            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var signingKeys = await GetSigningKeysAsync(host.Client, cancellationToken);
            var access = await TokenValidationTests.ValidateTokenAsync(
                document.RootElement.GetProperty("access_token").GetString()!,
                issuer,
                expectedAudience,
                signingKeys);
            var identity = await TokenValidationTests.ValidateTokenAsync(
                document.RootElement.GetProperty("id_token").GetString()!,
                issuer,
                clientId,
                signingKeys);

            Assert.Equal(expectedAudience, Assert.Single(access.Audiences));
            Assert.Equal(clientId, Assert.Single(identity.Audiences));
            Assert.DoesNotContain(identity.Claims, claim => claim.Type == "permissions");
            if (!string.Equals(expectedAudience, IntegrationClients.IdentityApiAudience, StringComparison.Ordinal))
            {
                Assert.DoesNotContain(access.Claims, claim => claim.Type == "permissions");
            }
            Assert.Contains(
                apiScope,
                document.RootElement.GetProperty("scope").GetString(),
                StringComparison.Ordinal);

            string[] servicePermissions =
            [
                IntegrationClients.IdentityUsersVerifyPermission,
                IntegrationClients.IdentityContactsReadPermission,
                IntegrationClients.DeportivaScopeReadPermission,
                IntegrationClients.DeportivaIntegrationReadPermission,
                IntegrationClients.SociosQuotaStatusReadPermission,
                IntegrationClients.SociosEventsReadPermission,
                IntegrationClients.SociosRecipientsResolvePermission,
            ];
            Assert.DoesNotContain(
                access.Claims,
                claim => string.Equals(claim.Type, "permissions", StringComparison.Ordinal)
                    && servicePermissions.Contains(claim.Value, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData(
            IntegrationClients.G3WebClientId,
            "openid profile socios.api identity.api",
            OpenIddictConstants.Errors.InvalidRequest)]
        [InlineData(
            IntegrationClients.G4WebClientId,
            "openid profile g4.api identity.api",
            OpenIddictConstants.Errors.InvalidRequest)]
        [InlineData(
            IntegrationClients.G2WebClientId,
            "openid profile identity.api",
            OpenIddictConstants.Errors.InvalidRequest)]
        [InlineData(
            IntegrationClients.G2WebClientId,
            "openid profile socios.api",
            OpenIddictConstants.Errors.InvalidRequest)]
        [InlineData(
            IntegrationClients.G2WebClientId,
            "openid profile deportiva.api offline_access",
            OpenIddictConstants.Errors.InvalidScope)]
        [InlineData(
            IntegrationClients.G2WebClientId,
            "openid profile",
            OpenIddictConstants.Errors.InvalidScope)]
        public async Task AuthorizationRejectsInvalidApiScopeCombinations(
            string clientId,
            string scopes,
            string expectedError)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var challenge = TokenValidationTests.CreateS256Challenge(
                "verificador-pkce-integracion-123456789");

            using var response = await host.Client.GetAsync(
                $"/connect/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(RedirectUri)}&response_type=code&scope={Uri.EscapeDataString(scopes)}&state=integration-state&nonce=integration-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.Redirect)
            {
                var location = response.Headers.Location!;
                Assert.Equal(RedirectUri, location.GetLeftPart(UriPartial.Path));
                Assert.Equal(
                    expectedError,
                    QueryHelpers.ParseQuery(location.Query)["error"].ToString());
                return;
            }

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains(expectedError, body, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(IntegrationClients.G2WebClientId, "deportiva.api", IntegrationClients.DeportivaApiAudience)]
        [InlineData(IntegrationClients.G3WebClientId, "socios.api", IntegrationClients.SociosApiAudience)]
        [InlineData(IntegrationClients.G3WebClientId, "identity.api", IntegrationClients.IdentityApiAudience)]
        [InlineData(IntegrationClients.G4WebClientId, "g4.api", IntegrationClients.G4ApiAudience)]
        [InlineData(IntegrationClients.G4WebClientId, "identity.api", IntegrationClients.IdentityApiAudience)]
        public async Task WebClientScopesWithoutEmailOmitEmailClaimsFromTokensAndUserInfo(
            string clientId,
            string apiScope,
            string expectedAudience)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensAsync(
                host.Client,
                clientId,
                $"openid profile {apiScope}",
                cancellationToken);

            using var document = JsonDocument.Parse(tokens);
            var tokenScopes = document.RootElement.GetProperty("scope").GetString()!.Split(' ');
            Assert.DoesNotContain("email", tokenScopes);
            var issuer = new Uri(host.Configuration["Identity:Issuer"]!, UriKind.Absolute).AbsoluteUri;
            var signingKeys = await GetSigningKeysAsync(host.Client, cancellationToken);
            var accessToken = document.RootElement.GetProperty("access_token").GetString()!;
            var access = await TokenValidationTests.ValidateTokenAsync(
                accessToken,
                issuer,
                expectedAudience,
                signingKeys);
            var identity = await TokenValidationTests.ValidateTokenAsync(
                document.RootElement.GetProperty("id_token").GetString()!,
                issuer,
                clientId,
                signingKeys);

            Assert.DoesNotContain(access.Claims, claim => claim.Type is "email" or "email_verified");
            Assert.DoesNotContain(identity.Claims, claim => claim.Type is "email" or "email_verified");
            Assert.Equal("Admin G1", access.Claims.Single(claim => claim.Type == "name").Value);
            Assert.Equal("Admin G1", identity.Claims.Single(claim => claim.Type == "name").Value);

            using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var userInfoResponse = await host.Client.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, userInfoResponse.StatusCode);
            using var userInfo = JsonDocument.Parse(await userInfoResponse.Content.ReadAsStringAsync(cancellationToken));
            var root = userInfo.RootElement;
            Assert.Equal(JsonValueKind.String, root.GetProperty("sub").ValueKind);
            Assert.Equal("usr_admin_club", root.GetProperty("sub").GetString());
            Assert.Equal(JsonValueKind.String, root.GetProperty("name").ValueKind);
            Assert.Equal("Admin G1", root.GetProperty("name").GetString());
            Assert.False(root.TryGetProperty("email", out _));
            Assert.False(root.TryGetProperty("email_verified", out _));
        }

        [Theory]
        [InlineData("openid profile identity.api", false)]
        [InlineData("openid profile email identity.api", true)]
        public async Task EmailClaimsFollowGrantedEmailScopeInTokensAndUserInfo(
            string scopes,
            bool includesEmail)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensAsync(
                host.Client,
                MockClients.ClientId,
                scopes,
                cancellationToken,
                MockClients.RedirectUri);

            using var document = JsonDocument.Parse(tokens);
            var tokenScopes = document.RootElement.GetProperty("scope").GetString()!.Split(' ');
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
            var accessToken = document.RootElement.GetProperty("access_token").GetString()!;
            var access = await TokenValidationTests.ValidateTokenAsync(
                accessToken,
                issuer,
                IntegrationClients.IdentityApiAudience,
                signingKeys);
            var identity = await TokenValidationTests.ValidateTokenAsync(
                document.RootElement.GetProperty("id_token").GetString()!,
                issuer,
                MockClients.ClientId,
                signingKeys);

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

            using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await host.Client.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var userInfo = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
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
        public async Task UserInfoSerializesFalseEmailVerifiedAsBoolean()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var tokens = await IssueTokensAsync(
                host.Client,
                MockClients.ClientId,
                "openid profile email identity.api",
                cancellationToken,
                MockClients.RedirectUri,
                "user.unverified");

            using var document = JsonDocument.Parse(tokens);
            var accessToken = document.RootElement.GetProperty("access_token").GetString()!;
            using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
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

        private static async Task<string> IssueTokensAsync(
            HttpClient client,
            string clientId,
            string scopes,
            CancellationToken cancellationToken,
            string redirectUri = RedirectUri,
            string personaKey = "admin.club")
        {
            var verifier = $"verificador-pkce-integracion-{clientId}-123456789";
            var challenge = TokenValidationTests.CreateS256Challenge(verifier);
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope={Uri.EscapeDataString(scopes)}&state=integration-state&nonce=integration-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);

            using var selectorRedirect = await client.GetAsync(
                authorize.Headers.Location!.OriginalString,
                cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, selectorPage.StatusCode);
            var antiforgery = ExtractAttribute(
                await selectorPage.Content.ReadAsStringAsync(cancellationToken),
                "data-antiforgery");

            using var selection = await client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = query["requestUri"].ToString(),
                    ["clientId"] = clientId,
                    ["personaKey"] = personaKey,
                    ["__RequestVerificationToken"] = antiforgery,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, selection.StatusCode);

            using var callback = await client.GetAsync(
                selection.Headers.Location!.OriginalString,
                cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
            Assert.False(string.IsNullOrWhiteSpace(code));

            using var response = await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = clientId,
                    ["code"] = code,
                    ["redirect_uri"] = redirectUri,
                    ["code_verifier"] = verifier,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(cancellationToken);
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
