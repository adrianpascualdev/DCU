using System.Net;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba <c>roles</c> y <c>role</c> en los JWT emitidos por el flujo real.
    /// </summary>
    public sealed class RolesClaimTests
    {
        private const string ModuleRedirectUri = "https://localhost:5173/auth/callback";

        [Theory]
        [InlineData(IntegrationClients.G2WebClientId, "deportiva.api", "coach.ana", "coach")]
        [InlineData(IntegrationClients.G3WebClientId, "socios.api", "member.active", "member")]
        [InlineData(IntegrationClients.G4WebClientId, "g4.api", "kit.staff", "kit_staff")]
        public async Task SingleRoleIsAListAndKeepsTheCompatibleClaim(
            string clientId, string apiScope, string personaKey, string expectedRole)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var tokens = await IssueAsync(
                host.Client, clientId, ModuleRedirectUri, $"openid profile {apiScope}", personaKey, cancellationToken);

            var access = ReadPayload(tokens, "access_token");
            AssertRoles(access, expectedRole);
            Assert.Equal(JsonValueKind.String, access.GetProperty("role").ValueKind);
            Assert.Equal(expectedRole, access.GetProperty("role").GetString());

            var identity = ReadPayload(tokens, "id_token");
            AssertRoles(identity, expectedRole);
            Assert.False(identity.TryGetProperty("role", out _));
        }

        [Fact]
        public async Task SeveralRolesAreAListInBothClaims()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using (var scope = host.Services.CreateScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                database.RoleAssignments.Add(new RoleAssignment
                {
                    AssignmentId = "asg_roles_claim_test",
                    UserId = "usr_member_active",
                    RoleCode = Constants.Roles.Tutor,
                    GrantedBy = "system",
                    GrantedAt = DateTimeOffset.UtcNow,
                    Reason = "Prueba con varios roles",
                });
                await database.SaveChangesAsync(cancellationToken);
            }

            using var tokens = await IssueAsync(
                host.Client, IntegrationClients.G3WebClientId, ModuleRedirectUri, "openid profile socios.api",
                "member.active", cancellationToken);

            var access = ReadPayload(tokens, "access_token");
            AssertRoles(access, "member", "tutor");
            Assert.Equal(
                ["member", "tutor"],
                access.GetProperty("role").EnumerateArray().Select(role => role.GetString()).Order(StringComparer.Ordinal));
            AssertRoles(ReadPayload(tokens, "id_token"), "member", "tutor");
        }

        [Fact]
        public async Task PersonWithoutRolesReceivesAnEmptyList()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var tokens = await IssueAsync(
                host.Client, IntegrationClients.G3WebClientId, ModuleRedirectUri, "openid profile socios.api",
                "user.no-role", cancellationToken);

            var access = ReadPayload(tokens, "access_token");
            AssertRoles(access);
            Assert.False(access.TryGetProperty("role", out _));
        }

        [Fact]
        public async Task IdentityTokenOmitsRolesWithoutProfileScope()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var tokens = await IssueAsync(
                host.Client, IntegrationClients.G3WebClientId, ModuleRedirectUri, "openid socios.api",
                "member.active", cancellationToken);

            AssertRoles(ReadPayload(tokens, "access_token"), "member");
            Assert.False(ReadPayload(tokens, "id_token").TryGetProperty("roles", out _));
        }

        [Fact]
        public async Task RenewedTokensKeepRolesAsAList()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var tokens = await IssueAsync(
                host.Client, MockClients.ClientId, MockClients.RedirectUri,
                "openid profile identity.api offline_access", "admin.club", cancellationToken);
            using var response = await host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = MockClients.ClientId,
                    ["refresh_token"] = tokens.RootElement.GetProperty("refresh_token").GetString()!,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var renewed = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

            var access = ReadPayload(renewed, "access_token");
            AssertRoles(access, "club_admin");
            Assert.Equal("club_admin", access.GetProperty("role").GetString());
            AssertRoles(ReadPayload(renewed, "id_token"), "club_admin");
        }

        private static void AssertRoles(JsonElement payload, params string[] expected)
        {
            var roles = payload.GetProperty("roles");
            Assert.Equal(JsonValueKind.Array, roles.ValueKind);
            Assert.Equal(expected, roles.EnumerateArray().Select(role => role.GetString()).Order(StringComparer.Ordinal));
        }

        private static JsonElement ReadPayload(JsonDocument tokens, string name)
        {
            var parts = tokens.RootElement.GetProperty(name).GetString()!.Split('.');
            Assert.Equal(3, parts.Length);
            using var payload = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
            return payload.RootElement.Clone();
        }

        private static async Task<JsonDocument> IssueAsync(
            HttpClient client,
            string clientId,
            string redirectUri,
            string scopes,
            string personaKey,
            CancellationToken cancellationToken)
        {
            const string verifier = "verificador-pkce-seguro-para-roles-123456789012345";
            var challenge = TokenValidationTests.CreateS256Challenge(verifier);
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={clientId}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope={Uri.EscapeDataString(scopes)}&state=roles-state&nonce=roles-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var page = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            const string marker = "data-antiforgery=\"";
            var start = page.IndexOf(marker, StringComparison.Ordinal);
            Assert.NotEqual(-1, start);
            start += marker.Length;
            var antiforgery = WebUtility.HtmlDecode(page[start..page.IndexOf('"', start)]);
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
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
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
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        }
    }
}
