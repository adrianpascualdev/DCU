using System.Net;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;

namespace G1.Identity.ContractTests
{
    /// <summary>Comprueba el logout RP-initiated con confirmación antiforgery y contexto OpenIddict cacheado.</summary>
    public sealed class LogoutFlowTests
    {
        [Fact]
        public async Task LogoutConfirmationDoesNotRevokeUntilTheProtectedPostCompletes()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, MockClients.PostLogoutRedirectUri, "logout-state", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            Assert.True(fields.ContainsKey("confirmationId"));
            Assert.True(fields.ContainsKey("__RequestVerificationToken"));
            Assert.DoesNotContain("request_uri", fields.Keys);
            Assert.DoesNotContain("id_token_hint", fields.Keys);
            Assert.DoesNotContain("post_logout_redirect_uri", fields.Keys);
            Assert.DoesNotContain("state", fields.Keys);
            using var beforeConfirmation = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, beforeConfirmation.StatusCode);

            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            var redirect = new Uri(Assert.Single(completed.Headers.GetValues("Location")));
            Assert.Equal(MockClients.PostLogoutRedirectUri, redirect.GetLeftPart(UriPartial.Path));
            Assert.Equal("logout-state", QueryHelpers.ParseQuery(redirect.Query)["state"].ToString());
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);
        }

        [Fact]
        public async Task LogoutWithoutHintUsesTheAuthenticatedBrowserCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var confirmation = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            using var completed = await CompleteLogoutAsync(host.Client, ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken)), cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
            Assert.False(completed.Headers.Location?.IsAbsoluteUri ?? false);
            Assert.Null(completed.Headers.Location);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);
        }

        [Fact]
        public async Task LogoutWithValidHintWithoutCookieRevokesOnlyTheHintedSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var authenticatedClient = host.CreateClient();
            using var secondClient = host.CreateClient();
            var issued = await IssueTokensAsync(authenticatedClient, cancellationToken);
            var second = await IssueTokensAsync(secondClient, cancellationToken);
            using var anonymousClient = host.CreateClient();

            using var confirmation = await StartLogoutAsync(anonymousClient, issued.IdToken, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(HttpStatusCode.NoContent, (await CompleteLogoutAsync(anonymousClient, fields, cancellationToken)).StatusCode);

            using var renewal = await RenewAsync(authenticatedClient, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);
            using var secondRenewal = await RenewAsync(secondClient, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsMissingCookieAndHint()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var client = host.CreateClient();

            using var response = await StartLogoutAsync(client, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsInvalidRedirectAndManipulatedHintWithoutRevoking()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var invalidRedirect = await StartLogoutAsync(host.Client, issued.IdToken, "https://localhost:3000/other", "state", cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalidRedirect.StatusCode);
            var manipulated = CorruptSignature(issued.IdToken);
            using var invalidHint = await StartLogoutAsync(host.Client, manipulated, MockClients.PostLogoutRedirectUri, "state", cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalidHint.StatusCode);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        }

        [Fact]
        public async Task LogoutPostRejectsMissingAntiforgeryAndReusedRequestContext()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, MockClients.PostLogoutRedirectUri, "state", cancellationToken);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            var missingAntiforgery = new Dictionary<string, string>(fields, StringComparer.Ordinal);
            missingAntiforgery.Remove("__RequestVerificationToken");

            using var invalidPost = await host.Client.PostAsync("/connect/logout", new FormUrlEncodedContent(missingAntiforgery), cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalidPost.StatusCode);
            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            using var reused = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);
        }

        [Fact]
        public async Task LogoutDoesNotAffectAnotherBrowserSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var firstClient = host.CreateClient();
            using var secondClient = host.CreateClient();
            var first = await IssueTokensAsync(firstClient, cancellationToken);
            var second = await IssueTokensAsync(secondClient, cancellationToken);

            using var confirmation = await StartLogoutAsync(firstClient, first.IdToken, MockClients.PostLogoutRedirectUri, "state", cancellationToken);
            using var completed = await CompleteLogoutAsync(firstClient, ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken)), cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            using var firstRenewal = await RenewAsync(firstClient, first.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(firstRenewal, cancellationToken);
            using var secondRenewal = await RenewAsync(secondClient, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        private static async Task<IssuedTokens> IssueTokensAsync(HttpClient client, CancellationToken cancellationToken)
        {
            const string verifier = "verificador-pkce-seguro-para-logout-123456789";
            var challenge = TokenValidationTests.CreateS256Challenge(verifier);
            using var authorize = await client.GetAsync($"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope=openid%20offline_access&nonce=logout-nonce&code_challenge={challenge}&code_challenge_method=S256", cancellationToken);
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
            var code = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["code"].ToString();
            using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = MockClients.ClientId, ["code"] = code,
                ["redirect_uri"] = MockClients.RedirectUri, ["code_verifier"] = verifier,
            }), cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return new IssuedTokens(tokens.RootElement.GetProperty("id_token").GetString()!, tokens.RootElement.GetProperty("refresh_token").GetString()!);
        }

        private static async Task<HttpResponseMessage> StartLogoutAsync(HttpClient client, string? hint, string? redirectUri, string? state, CancellationToken cancellationToken)
        {
            var initial = await client.GetAsync(QueryHelpers.AddQueryString("/connect/logout", new Dictionary<string, string?>
            {
                ["id_token_hint"] = hint, ["post_logout_redirect_uri"] = redirectUri, ["state"] = state,
            }), cancellationToken);
            if (initial.StatusCode != HttpStatusCode.Found || initial.Headers.Location is null)
            {
                return initial;
            }

            var location = initial.Headers.Location;
            initial.Dispose();
            var cachedRequest = location.IsAbsoluteUri ? location : new Uri(client.BaseAddress!, location);
            return await client.GetAsync(cachedRequest, cancellationToken);
        }

        private static Task<HttpResponseMessage> CompleteLogoutAsync(HttpClient client, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken) =>
            client.PostAsync("/connect/logout", new FormUrlEncodedContent(fields), cancellationToken);

        private static Task<HttpResponseMessage> RenewAsync(HttpClient client, string refreshToken, CancellationToken cancellationToken) =>
            client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = MockClients.ClientId, ["refresh_token"] = refreshToken,
            }), cancellationToken);

        private static async Task AssertInvalidGrantAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("invalid_grant", error.RootElement.GetProperty("error").GetString());
        }

        private static Dictionary<string, string> ExtractFields(string html)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var marker = "<input type=\"hidden\" name=\"";
            var offset = 0;
            while ((offset = html.IndexOf(marker, offset, StringComparison.Ordinal)) >= 0)
            {
                var nameStart = offset + marker.Length;
                var nameEnd = html.IndexOf('"', nameStart);
                var valueMarker = " value=\"";
                var valueStart = html.IndexOf(valueMarker, nameEnd, StringComparison.Ordinal) + valueMarker.Length;
                var valueEnd = html.IndexOf('"', valueStart);
                result[System.Net.WebUtility.HtmlDecode(html[nameStart..nameEnd])] = System.Net.WebUtility.HtmlDecode(html[valueStart..valueEnd]);
                offset = valueEnd + 1;
            }
            return result;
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

        private static string CorruptSignature(string token)
        {
            var parts = token.Split('.');
            Assert.Equal(3, parts.Length);
            var signature = WebEncoders.Base64UrlDecode(parts[2]);
            signature[0] ^= 0x01;
            parts[2] = WebEncoders.Base64UrlEncode(signature);
            return string.Join('.', parts);
        }

        private sealed record IssuedTokens(string IdToken, string RefreshToken);
    }
}
