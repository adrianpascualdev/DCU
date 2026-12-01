using System.Net;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba el logout RP-initiated basado en un ID token emitido por el mismo proveedor.
    /// </summary>
    public sealed class LogoutFlowTests
    {
        [Fact]
        public async Task LogoutWithValidHintRevokesItsRefreshTokenAndPreservesState()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var logout = await LogoutAsync(host.Client, issued.IdToken, MockClients.PostLogoutRedirectUri, "logout-state", cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
            var location = Assert.Single(logout.Headers.GetValues("Location"));
            var redirect = new Uri(location);
            Assert.Equal(MockClients.PostLogoutRedirectUri, redirect.GetLeftPart(UriPartial.Path));
            Assert.Equal("logout-state", QueryHelpers.ParseQuery(redirect.Query)["state"].ToString());

            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);
        }

        [Fact]
        public async Task LogoutRejectsUnregisteredRedirectWithoutRevokingSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var logout = await LogoutAsync(host.Client, issued.IdToken, "https://localhost:3000/other", "logout-state", cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsManipulatedHintWithoutRevokingSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            var manipulated = string.Concat(issued.IdToken[..^1], issued.IdToken[^1] == 'a' ? "b" : "a");

            using var logout = await LogoutAsync(host.Client, manipulated, MockClients.PostLogoutRedirectUri, "logout-state", cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        }

        [Fact]
        public async Task RepeatedLogoutIsIdempotent()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var first = await LogoutAsync(host.Client, issued.IdToken, MockClients.PostLogoutRedirectUri, "first", cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
            using var repeated = await LogoutAsync(host.Client, issued.IdToken, MockClients.PostLogoutRedirectUri, "second", cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, repeated.StatusCode);
            var location = Assert.Single(repeated.Headers.GetValues("Location"));
            Assert.Equal("second", QueryHelpers.ParseQuery(new Uri(location).Query)["state"].ToString());
        }

        [Fact]
        public async Task LogoutDoesNotAffectAnotherSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var firstClient = host.CreateClient();
            using var secondClient = host.CreateClient();
            var first = await IssueTokensAsync(firstClient, cancellationToken);
            var second = await IssueTokensAsync(secondClient, cancellationToken);

            using var logout = await LogoutAsync(firstClient, first.IdToken, MockClients.PostLogoutRedirectUri, "logout-state", cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
            using var firstRenewal = await RenewAsync(firstClient, first.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(firstRenewal, cancellationToken);
            using var secondRenewal = await RenewAsync(secondClient, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        private static async Task<IssuedTokens> IssueTokensAsync(HttpClient client, CancellationToken cancellationToken)
        {
            const string verifier = "verificador-pkce-seguro-para-logout-123456789";
            var challenge = TokenValidationTests.CreateS256Challenge(verifier);
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20offline_access&nonce=logout-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var html = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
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
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
            using var response = await client.PostAsync(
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
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return new IssuedTokens(
                tokens.RootElement.GetProperty("id_token").GetString()!,
                tokens.RootElement.GetProperty("refresh_token").GetString()!);
        }

        private static Task<HttpResponseMessage> LogoutAsync(HttpClient client, string idTokenHint, string redirectUri, string state, CancellationToken cancellationToken)
        {
            var path = QueryHelpers.AddQueryString("/connect/logout", new Dictionary<string, string?>
            {
                ["id_token_hint"] = idTokenHint,
                ["post_logout_redirect_uri"] = redirectUri,
                ["state"] = state,
            });
            return client.GetAsync(path, cancellationToken);
        }

        private static Task<HttpResponseMessage> RenewAsync(HttpClient client, string refreshToken, CancellationToken cancellationToken) =>
            client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = MockClients.ClientId,
                ["refresh_token"] = refreshToken,
            }), cancellationToken);

        private static async Task AssertInvalidGrantAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("invalid_grant", error.RootElement.GetProperty("error").GetString());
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

        private sealed record IssuedTokens(string IdToken, string RefreshToken);
    }
}
