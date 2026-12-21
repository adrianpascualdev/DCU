using System.Net;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests
{
    /// <summary>Comprueba el logout RP-initiated con confirmación antiforgery y contexto OpenIddict cacheado.</summary>
    public sealed class LogoutFlowTests
    {
        private const string SecondClientId = "cli_contract_logout";
        private const string SecondClientRedirectUri = "https://localhost:3001/callback";
        private const string SecondClientPostLogoutRedirectUri = "https://localhost:3001/";
        [Fact]
        public async Task LogoutConfirmationDoesNotRevokeUntilTheProtectedPostCompletes()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, MockClients.PostLogoutRedirectUri, "logout-state", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                confirmation,
                "/connect/logout",
                "get",
                HttpStatusCode.OK,
                cancellationToken,
                validateHeaders: true);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            Assert.True(fields.ContainsKey("confirmationId"));
            Assert.True(fields.ContainsKey("__RequestVerificationToken"));
            Assert.DoesNotContain("request_uri", fields.Keys);
            Assert.DoesNotContain("id_token_hint", fields.Keys);
            Assert.DoesNotContain("post_logout_redirect_uri", fields.Keys);
            Assert.DoesNotContain("state", fields.Keys);
            using var beforeConfirmation = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, beforeConfirmation.StatusCode);
            var rotatedRefreshToken = await ReadRefreshTokenAsync(beforeConfirmation, cancellationToken);

            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                completed,
                "/connect/logout",
                "post",
                HttpStatusCode.Redirect,
                cancellationToken,
                validateHeaders: true);
            var redirect = new Uri(Assert.Single(completed.Headers.GetValues("Location")));
            Assert.Equal(MockClients.PostLogoutRedirectUri, redirect.GetLeftPart(UriPartial.Path));
            Assert.Equal("logout-state", QueryHelpers.ParseQuery(redirect.Query)["state"].ToString());
            using var renewal = await RenewAsync(host.Client, rotatedRefreshToken, cancellationToken);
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
            await ContractResponseAssertions.MatchesAsync(
                confirmation,
                "/connect/logout",
                "get",
                HttpStatusCode.OK,
                cancellationToken,
                validateHeaders: true);
            using var completed = await CompleteLogoutAsync(host.Client, ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken)), cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                completed,
                "/connect/logout",
                "post",
                HttpStatusCode.NoContent,
                cancellationToken);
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
            await ContractResponseAssertions.MatchesAsync(
                response,
                "/connect/logout",
                "get",
                HttpStatusCode.BadRequest,
                cancellationToken,
                validateHeaders: true);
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
            await ContractResponseAssertions.MatchesAsync(
                invalidPost,
                "/connect/logout",
                "post",
                HttpStatusCode.BadRequest,
                cancellationToken,
                validateHeaders: true);
            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            using var reused = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                reused,
                "/connect/logout",
                "post",
                HttpStatusCode.BadRequest,
                cancellationToken,
                validateHeaders: true);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);
        }

        [Fact]
        public async Task LogoutRejectsConfirmationWhenThePersonaChangesBetweenGetAndPost()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var first = await IssueTokensAsync(browser, cancellationToken, "admin.club");
            using var confirmation = await StartLogoutAsync(browser, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));

            // El mismo navegador cambia de persona: se descarta la cookie SSO y se elige otra
            // persona. El token antiforgery y la confirmación se emitieron para la anterior.
            cookies.SetCookies(
                browser.BaseAddress!,
                $"{Constants.Antiforgery.SessionCookieName}=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT");
            var second = await IssueTokensAsync(browser, cancellationToken, "coach.ana");
            Assert.NotEqual(GetSessionId(first.IdToken), GetSessionId(second.IdToken));

            using var rejected = await CompleteLogoutAsync(browser, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

            using var firstRenewal = await RenewAsync(browser, first.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, firstRenewal.StatusCode);
            using var secondRenewal = await RenewAsync(browser, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        [Fact]
        public async Task LogoutPostWithCookieAndAuthorizationUsesOnlyTheConfirmedCookieSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var browser = host.CreateClient();
            using var otherBrowser = host.CreateClient();
            var confirmed = await IssueTokensAsync(browser, cancellationToken, "admin.club");
            var other = await IssueTokensAsync(otherBrowser, cancellationToken, "coach.ana");
            Assert.NotEqual(GetSessionId(confirmed.IdToken), GetSessionId(other.IdToken));

            using var confirmation = await StartLogoutAsync(browser, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));

            using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/logout")
            {
                Content = new FormUrlEncodedContent(fields),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                other.AccessToken);

            using var completed = await browser.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);

            using var confirmedRenewal = await RenewAsync(browser, confirmed.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(confirmedRenewal, cancellationToken);
            using var otherRenewal = await RenewAsync(otherBrowser, other.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, otherRenewal.StatusCode);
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

        [Fact]
        public async Task LogoutSelectorRevokesOnlyTheSelectedBrowserSessionAndKeepsTheCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var first = await IssueTokensAsync(host.Client, cancellationToken);
            var second = await IssueTokensAsync(host.Client, cancellationToken);
            Assert.NotEqual(GetSessionId(first.IdToken), GetSessionId(second.IdToken));

            using var confirmation = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);
            var html = await confirmation.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            Assert.Contains("<select id=\"sessionId\"", html, StringComparison.Ordinal);
            var fields = ExtractFields(html);
            fields["sessionId"] = GetSessionId(first.IdToken);
            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);

            using var firstRenewal = await RenewAsync(host.Client, first.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(firstRenewal, cancellationToken);
            using var secondRenewal = await RenewAsync(host.Client, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);

            using var retainedCookieLogout = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, retainedCookieLogout.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsExpiredConfirmationContext()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, time);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, null, null, cancellationToken);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            var cookie = Assert.Single(confirmation.Headers.GetValues("Set-Cookie"), value => value.StartsWith("logout_confirm_", StringComparison.Ordinal));
            var expires = ExtractCookieExpiry(cookie);
            time.Advance(expires - time.GetUtcNow() + TimeSpan.FromSeconds(1));

            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, completed.StatusCode);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsManipulatedConfirmationIdentifier()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, null, null, cancellationToken);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            fields["confirmationId"] = "invalid-confirmation";

            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, completed.StatusCode);
            using var renewal = await RenewAsync(host.Client, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        }

        [Fact]
        public async Task LogoutConfirmationCannotBeUsedFromAnotherBrowser()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, null, null, cancellationToken);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            using var anotherBrowser = host.CreateClient();

            using var rejected = await CompleteLogoutAsync(anotherBrowser, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        }

        [Fact]
        public async Task LogoutConfirmationCanOnlyBeConsumedOnceConcurrently()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            using var confirmation = await StartLogoutAsync(host.Client, issued.IdToken, null, null, cancellationToken);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));

            var responses = await Task.WhenAll(
                CompleteLogoutAsync(host.Client, fields, cancellationToken),
                CompleteLogoutAsync(host.Client, fields, cancellationToken));
            try
            {
                Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
                Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
            }
            finally
            {
                foreach (var response in responses)
                {
                    response.Dispose();
                }
            }
        }

        [Fact]
        public async Task LogoutRejectsHintForAnotherAuthenticatedUser()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var firstBrowser = host.CreateClient();
            using var secondBrowser = host.CreateClient();
            var first = await IssueTokensAsync(firstBrowser, cancellationToken, "admin.club");
            var second = await IssueTokensAsync(secondBrowser, cancellationToken, "coach.ana");

            using var response = await StartLogoutAsync(firstBrowser, second.IdToken, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var firstRenewal = await RenewAsync(firstBrowser, first.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, firstRenewal.StatusCode);
            using var secondRenewal = await RenewAsync(secondBrowser, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        [Fact]
        public async Task LogoutRequestForAnotherClientCannotRevokeSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            await RegisterSecondClientAsync(host.Services, cancellationToken);
            using var browser = host.CreateClient();
            var first = await IssueTokensAsync(browser, cancellationToken);
            Assert.Equal(MockClients.ClientId, first.ClientId);

            using var rejected = await StartLogoutAsync(
                browser, null, SecondClientPostLogoutRedirectUri, null, cancellationToken, SecondClientId);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            using var firstRenewal = await RenewAsync(browser, first.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, firstRenewal.StatusCode);
            var firstRotatedRefreshToken = await ReadRefreshTokenAsync(firstRenewal, cancellationToken);

            var second = await IssueTokensAsync(
                browser, cancellationToken, "admin.club", SecondClientId, SecondClientRedirectUri);
            using var confirmation = await StartLogoutAsync(
                browser, null, SecondClientPostLogoutRedirectUri, null, cancellationToken, SecondClientId);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(GetSessionId(second.IdToken), fields["sessionId"]);

            using var completed = await CompleteLogoutAsync(browser, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            var redirect = new Uri(Assert.Single(completed.Headers.GetValues("Location")));
            Assert.Equal(SecondClientPostLogoutRedirectUri, redirect.GetLeftPart(UriPartial.Path));
            using var firstAfterLogout = await RenewAsync(browser, firstRotatedRefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, firstAfterLogout.StatusCode);
            using var secondAfterLogout = await RenewAsync(browser, second.RefreshToken, cancellationToken, SecondClientId);
            await AssertInvalidGrantAsync(secondAfterLogout, cancellationToken);
        }

        [Fact]
        public async Task LogoutRejectsHintFromAnotherClient()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            await RegisterSecondClientAsync(host.Services, cancellationToken);
            using var browser = host.CreateClient();
            var issued = await IssueTokensAsync(browser, cancellationToken);

            using var rejected = await StartLogoutAsync(
                browser, issued.IdToken, SecondClientPostLogoutRedirectUri, null, cancellationToken, SecondClientId);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            using var renewal = await RenewAsync(browser, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsHintFromAnotherBrowserWithAuthenticatedCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var firstBrowser = host.CreateClient();
            using var secondBrowser = host.CreateClient();
            var first = await IssueTokensAsync(firstBrowser, cancellationToken);
            var second = await IssueTokensAsync(secondBrowser, cancellationToken);
            Assert.NotEqual(GetSessionId(first.IdToken), GetSessionId(second.IdToken));

            using var rejected = await StartLogoutAsync(
                firstBrowser, second.IdToken, MockClients.PostLogoutRedirectUri, null, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            using var firstRenewal = await RenewAsync(firstBrowser, first.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, firstRenewal.StatusCode);
            using var secondRenewal = await RenewAsync(secondBrowser, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        [Fact]
        public async Task LogoutRejectsSessionIdOutsideTheAuthorizedSet()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var firstBrowser = host.CreateClient();
            using var secondBrowser = host.CreateClient();
            var first = await IssueTokensAsync(firstBrowser, cancellationToken);
            var second = await IssueTokensAsync(secondBrowser, cancellationToken);
            using var confirmation = await StartLogoutAsync(firstBrowser, null, null, null, cancellationToken);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            Assert.True(fields.TryGetValue("sessionId", out var authorizedSessionId));
            Assert.Equal(GetSessionId(first.IdToken), authorizedSessionId);
            fields["sessionId"] = GetSessionId(second.IdToken);

            using var rejected = await CompleteLogoutAsync(firstBrowser, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            using var firstRenewal = await RenewAsync(firstBrowser, first.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, firstRenewal.StatusCode);
            var firstRotatedRefreshToken = await ReadRefreshTokenAsync(firstRenewal, cancellationToken);
            using var secondRenewal = await RenewAsync(secondBrowser, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
            var secondRotatedRefreshToken = await ReadRefreshTokenAsync(secondRenewal, cancellationToken);

            fields["sessionId"] = authorizedSessionId;
            using var completed = await CompleteLogoutAsync(firstBrowser, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
            using var firstAfterLogout = await RenewAsync(firstBrowser, firstRotatedRefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(firstAfterLogout, cancellationToken);
            using var secondAfterLogout = await RenewAsync(secondBrowser, secondRotatedRefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondAfterLogout.StatusCode);
        }

        [Fact]
        public async Task LogoutDeletesCookieWhenTheLastSessionCloses()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            using var confirmation = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);

            using var completed = await CompleteLogoutAsync(
                host.Client,
                ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken)),
                cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
            Assert.True(HasDeletedSessionCookie(completed));
            using var anonymousLogout = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, anonymousLogout.StatusCode);
        }

        [Fact]
        public async Task LogoutRedirectKeepsCookieWhileAnotherBrowserSessionRemains()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var first = await IssueTokensAsync(host.Client, cancellationToken);
            var second = await IssueTokensAsync(host.Client, cancellationToken);
            using var selector = await StartLogoutAsync(
                host.Client, null, MockClients.PostLogoutRedirectUri, "state", cancellationToken, MockClients.ClientId);
            Assert.Equal(HttpStatusCode.OK, selector.StatusCode);
            var fields = ExtractFields(await selector.Content.ReadAsStringAsync(cancellationToken));
            fields["sessionId"] = GetSessionId(first.IdToken);

            using var completed = await CompleteLogoutAsync(host.Client, fields, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
            var redirect = new Uri(Assert.Single(completed.Headers.GetValues("Location")));
            Assert.Equal(MockClients.PostLogoutRedirectUri, redirect.GetLeftPart(UriPartial.Path));
            Assert.False(HasDeletedSessionCookie(completed));
            using var retainedCookieLogout = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, retainedCookieLogout.StatusCode);
            using var secondRenewal = await RenewAsync(host.Client, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);

            using var lastConfirmation = await StartLogoutAsync(
                host.Client, null, MockClients.PostLogoutRedirectUri, null, cancellationToken, MockClients.ClientId);
            using var lastCompleted = await CompleteLogoutAsync(
                host.Client,
                ExtractFields(await lastConfirmation.Content.ReadAsStringAsync(cancellationToken)),
                cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, lastCompleted.StatusCode);
            Assert.True(HasDeletedSessionCookie(lastCompleted));
            using var anonymousLogout = await StartLogoutAsync(host.Client, null, null, null, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, anonymousLogout.StatusCode);
        }

        private static async Task RegisterSecondClientAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            using var scope = services.CreateScope();
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = SecondClientId,
                ClientType = OpenIddictConstants.ClientTypes.Public,
                ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
                DisplayName = "Cliente OAuth de pruebas de logout",
                RedirectUris = { new Uri(SecondClientRedirectUri, UriKind.Absolute) },
                PostLogoutRedirectUris = { new Uri(SecondClientPostLogoutRedirectUri, UriKind.Absolute) },
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    OpenIddictConstants.Permissions.Endpoints.EndSession,
                    OpenIddictConstants.Permissions.Endpoints.Token,
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                    OpenIddictConstants.Permissions.ResponseTypes.Code,
                    OpenIddictConstants.Permissions.Scopes.Email,
                    OpenIddictConstants.Permissions.Scopes.Profile,
                    OpenIddictConstants.Permissions.Prefixes.Scope + "identity.api",
                },
                Requirements =
                {
                    OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
                },
            }, cancellationToken);
        }

        private static async Task<IssuedTokens> IssueTokensAsync(
            HttpClient client,
            CancellationToken cancellationToken,
            string personaKey = "admin.club",
            string clientId = MockClients.ClientId,
            string redirectUri = MockClients.RedirectUri)
        {
            const string verifier = "verificador-pkce-seguro-para-logout-123456789";
            var challenge = TokenValidationTests.CreateS256Challenge(verifier);
            using var authorize = await client.GetAsync($"/connect/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope=openid%20offline_access&nonce=logout-nonce&code_challenge={challenge}&code_challenge_method=S256", cancellationToken);
            var location = authorize.Headers.Location ?? throw new InvalidOperationException("La autorización no redirigió.");
            var target = location.IsAbsoluteUri ? location : new Uri(client.BaseAddress!, location);
            if (string.Equals(target.AbsolutePath, "/connect/authorize", StringComparison.Ordinal))
            {
                using var cachedAuthorization = await client.GetAsync(target, cancellationToken);
                location = cachedAuthorization.Headers.Location ?? throw new InvalidOperationException("La autorización cacheada no redirigió.");
                target = location.IsAbsoluteUri ? location : new Uri(client.BaseAddress!, location);
            }

            if (string.Equals(target.AbsolutePath, "/identity/select-persona", StringComparison.Ordinal))
            {
                var query = QueryHelpers.ParseQuery(target.Query);
                using var selectorPage = await client.GetAsync(target.PathAndQuery, cancellationToken);
                var antiforgery = ExtractAttribute(await selectorPage.Content.ReadAsStringAsync(cancellationToken), "data-antiforgery");
                using var selection = await client.PostAsync("/identity/select-persona", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = query["requestUri"].ToString(), ["clientId"] = clientId,
                    ["personaKey"] = personaKey, ["__RequestVerificationToken"] = antiforgery,
                }), cancellationToken);
                location = selection.Headers.Location ?? throw new InvalidOperationException("La selección no redirigió.");
                target = location.IsAbsoluteUri ? location : new Uri(client.BaseAddress!, location);
            }

            if (string.Equals(target.AbsolutePath, "/connect/authorize", StringComparison.Ordinal))
            {
                using var completedAuthorization = await client.GetAsync(target, cancellationToken);
                location = completedAuthorization.Headers.Location ?? throw new InvalidOperationException("La autorización completada no redirigió.");
                target = location.IsAbsoluteUri ? location : new Uri(client.BaseAddress!, location);
            }

            if (!string.Equals(target.GetLeftPart(UriPartial.Path), redirectUri, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("La autorización no devolvió el callback registrado.");
            }

            var code = QueryHelpers.ParseQuery(target.Query)["code"].ToString();
            return await ExchangeCodeAsync(client, code, verifier, clientId, redirectUri, cancellationToken);
        }

        private static async Task<IssuedTokens> ExchangeCodeAsync(
            HttpClient client,
            string code,
            string verifier,
            string clientId,
            string redirectUri,
            CancellationToken cancellationToken)
        {
            using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code,
                ["redirect_uri"] = redirectUri, ["code_verifier"] = verifier,
            }), cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return new IssuedTokens(
                clientId,
                tokens.RootElement.GetProperty("access_token").GetString()!,
                tokens.RootElement.GetProperty("id_token").GetString()!,
                tokens.RootElement.GetProperty("refresh_token").GetString()!);
        }

        private static string GetSessionId(string idToken)
        {
            var parts = idToken.Split('.');
            Assert.Equal(3, parts.Length);
            using var payload = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
            return payload.RootElement.GetProperty("sid").GetString() ?? throw new InvalidOperationException("El ID token no contiene sid.");
        }

        private static DateTimeOffset ExtractCookieExpiry(string setCookie)
        {
            const string marker = "expires=";
            var start = setCookie.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            Assert.NotEqual(-1, start);
            start += marker.Length;
            var end = setCookie.IndexOf(';', start);
            return DateTimeOffset.Parse(setCookie[start..end], System.Globalization.CultureInfo.InvariantCulture);
        }

        private static async Task<HttpResponseMessage> StartLogoutAsync(
            HttpClient client,
            string? hint,
            string? redirectUri,
            string? state,
            CancellationToken cancellationToken,
            string? clientId = null)
        {
            var parameters = new List<string>();
            if (!string.IsNullOrWhiteSpace(hint))
            {
                parameters.Add($"id_token_hint={Uri.EscapeDataString(hint)}");
            }

            if (!string.IsNullOrWhiteSpace(redirectUri))
            {
                parameters.Add($"post_logout_redirect_uri={Uri.EscapeDataString(redirectUri)}");
            }

            if (!string.IsNullOrWhiteSpace(state))
            {
                parameters.Add($"state={Uri.EscapeDataString(state)}");
            }

            if (!string.IsNullOrWhiteSpace(clientId))
            {
                parameters.Add($"client_id={Uri.EscapeDataString(clientId)}");
            }

            var logoutUri = parameters.Count == 0
                ? "/connect/logout"
                : string.Concat("/connect/logout?", string.Join("&", parameters));
            var initial = await client.GetAsync(logoutUri, cancellationToken);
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

        private static Task<HttpResponseMessage> RenewAsync(
            HttpClient client,
            string refreshToken,
            CancellationToken cancellationToken,
            string clientId = MockClients.ClientId) =>
            client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = refreshToken,
            }), cancellationToken);

        private static async Task<string> ReadRefreshTokenAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return body.RootElement.GetProperty("refresh_token").GetString()
                ?? throw new InvalidOperationException("La renovación no devolvió refresh token.");
        }

        private static async Task AssertInvalidGrantAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var request = Assert.IsType<HttpRequestMessage>(response.RequestMessage);
            await ContractResponseAssertions.MatchesAsync(
                response,
                request.RequestUri!.AbsolutePath,
                request.Method.Method,
                HttpStatusCode.BadRequest,
                cancellationToken,
                validateHeaders: true);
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

        private static bool HasDeletedSessionCookie(HttpResponseMessage response) =>
            response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(cookie =>
                cookie.StartsWith(Constants.Antiforgery.SessionCookieName + "=", StringComparison.Ordinal)
                && cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

        private sealed record IssuedTokens(string ClientId, string AccessToken, string IdToken, string RefreshToken);

        private sealed class MutableTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            internal MutableTimeProvider(DateTimeOffset now) => _now = now;

            public override DateTimeOffset GetUtcNow() => _now;

            internal void Advance(TimeSpan value) => _now = _now.Add(value);
        }
    }
}
