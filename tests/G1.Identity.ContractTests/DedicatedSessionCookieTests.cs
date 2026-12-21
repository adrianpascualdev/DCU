using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Models;
using G1.Identity.Mock.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SessionSettings = G1.Identity.Mock.Settings.SessionOptions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Regresiones de la cookie de sesión dedicada de la API (diseño C de DEV2).
    /// </summary>
    public sealed class DedicatedSessionCookieTests
    {
        private const string MePath = "/api/v1/identity/me";

        [Fact]
        public async Task ValidDedicatedSessionCookieReturnsCurrentIdentity()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);
            var dedicatedCookie = GetCookie(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            Assert.False(string.IsNullOrWhiteSpace(dedicatedCookie));

            using var response = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("usr_admin_club", body.RootElement.GetProperty("userId").GetString());
            Assert.Equal(issued.SessionId, body.RootElement.GetProperty("sessionId").GetString());
        }

        [Fact]
        public async Task CookieAndBearerForTheSameSessionReturnEquivalentIdentity()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var cookieResponse = await host.Client.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, cookieResponse.StatusCode);
            using var cookieBody = JsonDocument.Parse(await cookieResponse.Content.ReadAsStringAsync(cancellationToken));

            using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issued.AccessToken);
            using var bearerResponse = await host.Client.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, bearerResponse.StatusCode);
            using var bearerBody = JsonDocument.Parse(await bearerResponse.Content.ReadAsStringAsync(cancellationToken));

            foreach (var property in new[] { "userId", "displayName", "email", "emailVerified", "phoneVerified", "sessionId" })
            {
                Assert.Equal(
                    cookieBody.RootElement.GetProperty(property).GetRawText(),
                    bearerBody.RootElement.GetProperty(property).GetRawText());
            }

            Assert.Equal(
                cookieBody.RootElement.GetProperty("roles").GetRawText(),
                bearerBody.RootElement.GetProperty("roles").GetRawText());
            Assert.Equal(
                cookieBody.RootElement.GetProperty("permissions").GetRawText(),
                bearerBody.RootElement.GetProperty("permissions").GetRawText());
            Assert.Equal(
                cookieBody.RootElement.GetProperty("authenticationMethods").GetRawText(),
                bearerBody.RootElement.GetProperty("authenticationMethods").GetRawText());

            var cookieExpiry = cookieBody.RootElement.GetProperty("expiresAt").GetDateTimeOffset();
            var bearerExpiry = bearerBody.RootElement.GetProperty("expiresAt").GetDateTimeOffset();
            Assert.InRange((bearerExpiry - cookieExpiry).Duration(), TimeSpan.Zero, TimeSpan.FromSeconds(5));
        }

        [Fact]
        public async Task SsoCookieWithoutDedicatedSessionCookieIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            await IssueTokensAsync(browser, cancellationToken);
            Assert.False(string.IsNullOrWhiteSpace(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.Antiforgery.SessionCookieName)));

            cookies.SetCookies(
                browser.BaseAddress!,
                $"{Constants.SessionCookie.Name}=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT");

            using var response = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("identity.session.invalid", body.RootElement.GetProperty("code").GetString());
        }

        [Fact]
        public async Task RevokedDedicatedSessionCookieIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            var sessions = host.Services.GetRequiredService<ISessionService>();
            Assert.Equal(
                SessionMutationResult.Revoked,
                sessions.Revoke("usr_admin_club", issued.SessionId, Constants.Sessions.UserRevokedReason));

            using var response = await host.Client.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task ExpiredDedicatedSessionCookieIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                timeProvider: time,
                mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(MePath, cancellationToken)).StatusCode);

            time.Advance(TimeSpan.FromMinutes(31));

            using var response = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.True(HasDeletedDedicatedCookie(response));
            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            Assert.False(string.IsNullOrWhiteSpace(issued.SessionId));
        }

        [Fact]
        public async Task DedicatedCookieIsNotReissuedOnMeOrRefresh()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);
            Assert.False(string.IsNullOrWhiteSpace(issued.RefreshToken));

            var before = GetCookieObject(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            Assert.True(before.Secure);
            Assert.True(before.HttpOnly);

            for (var index = 0; index < 2; index++)
            {
                using var me = await browser.GetAsync(MePath, cancellationToken);
                Assert.Equal(HttpStatusCode.OK, me.StatusCode);
                AssertNoDedicatedSetCookie(me);
            }

            using var refresh = await browser.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = MockClients.ClientId,
                    ["refresh_token"] = issued.RefreshToken!,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            AssertNoDedicatedSetCookie(refresh);

            var after = GetCookieObject(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            Assert.Equal(before.Value, after.Value);
            Assert.Equal(before.Expires, after.Expires);
        }

        [Fact]
        public async Task DedicatedCookieIsSessionScopedAndRespectsIdleAndAbsoluteBounds()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                timeProvider: time,
                mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);

            var session = host.Services.GetRequiredService<ISessionService>()
                .ListActive("usr_admin_club")
                .Single(candidate => candidate.SessionId == issued.SessionId);
            var cookie = GetCookieObject(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            Assert.Equal(DateTime.MinValue, cookie.Expires);
            Assert.True(session.ExpiresAt > session.CreatedAt);
            Assert.True(session.AbsoluteExpiresAt > session.ExpiresAt);
            Assert.InRange((session.ExpiresAt - session.CreatedAt).TotalMinutes, 29.0, 31.0);
            Assert.InRange((session.AbsoluteExpiresAt - session.CreatedAt).TotalHours, 11.9, 12.1);
        }

        [Fact]
        public async Task AbsoluteExpiryRejectsContinuousActivityWithoutRenewingTheCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                timeProvider: time,
                mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);
            var sessions = host.Services.GetRequiredService<ISessionService>();
            var before = GetCookieObject(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);

            for (var index = 0; index < 35; index++)
            {
                time.Advance(TimeSpan.FromMinutes(20));
                Assert.True(sessions.Touch(issued.SessionId));
            }

            using (var active = await browser.GetAsync(MePath, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, active.StatusCode);
                AssertNoDedicatedSetCookie(active);
            }

            Assert.Equal(before.Expires, GetCookieObject(cookies, browser.BaseAddress!, Constants.SessionCookie.Name).Expires);

            time.Advance(TimeSpan.FromMinutes(20));
            using var expired = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
            AssertNoDedicatedSetCookie(expired);
        }

        [Fact]
        public async Task RevokingOneSessionKeepsDedicatedCookieForAnotherActiveSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var first = await IssueTokensAsync(browser, cancellationToken);
            var second = await IssueTokensAsync(browser, cancellationToken);
            Assert.NotEqual(first.SessionId, second.SessionId);
            using (var me = await browser.GetAsync(MePath, cancellationToken))
            {
                using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(second.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }

            RemoveCookie(cookies, browser, Constants.Antiforgery.SessionCookieName);
            using (var request = new HttpRequestMessage(
                HttpMethod.Delete,
                $"/api/v1/identity/sessions/{Uri.EscapeDataString(first.SessionId)}"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
                using var revoked = await browser.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                AssertNoDedicatedSetCookie(revoked);
            }

            Assert.NotNull(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using (var me = await browser.GetAsync(MePath, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, me.StatusCode);
                using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(second.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }

            using (var request = new HttpRequestMessage(
                HttpMethod.Delete,
                $"/api/v1/identity/sessions/{Uri.EscapeDataString(second.SessionId)}"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
                using var revoked = await browser.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                Assert.True(HasDeletedDedicatedCookie(revoked));
            }

            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using var after = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        }

        [Fact]
        public async Task RevokeAllKeepsDedicatedCookieWhileItsSessionIsTheCurrentOne()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var first = await IssueTokensAsync(browser, cancellationToken);
            var second = await IssueTokensAsync(browser, cancellationToken);
            Assert.NotEqual(first.SessionId, second.SessionId);
            RemoveCookie(cookies, browser, Constants.Antiforgery.SessionCookieName);

            using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/sessions/revoke-all")
            {
                Content = JsonContent.Create(new { keepCurrentSession = true }),
            })
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
                using var revoked = await browser.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                AssertNoDedicatedSetCookie(revoked);
            }

            Assert.NotNull(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using (var me = await browser.GetAsync(MePath, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, me.StatusCode);
                using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(second.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }

            using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/sessions/revoke-all")
            {
                Content = JsonContent.Create(new { keepCurrentSession = false }),
            })
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
                using var revoked = await browser.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                Assert.True(HasDeletedDedicatedCookie(revoked));
            }

            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using var after = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        }

        [Fact]
        public async Task RevokeAllKeepingCurrentClearsDedicatedCookieForTheRevokedOtherSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var first = await IssueTokensAsync(browser, cancellationToken);
            var second = await IssueTokensAsync(browser, cancellationToken);
            Assert.NotEqual(first.SessionId, second.SessionId);
            RemoveCookie(cookies, browser, Constants.Antiforgery.SessionCookieName);

            using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/sessions/revoke-all")
            {
                Content = JsonContent.Create(new { keepCurrentSession = true }),
            })
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", first.AccessToken);
                using var revoked = await browser.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                Assert.True(HasDeletedDedicatedCookie(revoked));
            }

            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using var after = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        }

        [Fact]
        public async Task RevokeAllDoesNotClearAnotherUsersActiveDedicatedCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var browserCookies = new CookieContainer();
            using var browser = host.CreateClient(browserCookies);
            var browserSession = await IssueTokensAsync(browser, cancellationToken, "coach.ana");
            using var otherBrowser = host.CreateClient();
            var otherSession = await IssueTokensAsync(otherBrowser, cancellationToken, "admin.club");
            RemoveCookie(browserCookies, browser, Constants.Antiforgery.SessionCookieName);

            using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/sessions/revoke-all")
            {
                Content = JsonContent.Create(new { keepCurrentSession = false }),
            })
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", otherSession.AccessToken);
                using var revoked = await browser.SendAsync(request, cancellationToken);
                Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
                AssertNoDedicatedSetCookie(revoked);
            }

            Assert.NotNull(GetCookieOrNull(browserCookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using var me = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("usr_coach_ana", body.RootElement.GetProperty("userId").GetString());
            Assert.Equal(browserSession.SessionId, body.RootElement.GetProperty("sessionId").GetString());
        }

        [Fact]
        public async Task SameUserSessionsAreIsolatedAcrossBrowsers()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var firstCookies = new CookieContainer();
            using var firstBrowser = host.CreateClient(firstCookies);
            var first = await IssueTokensAsync(firstBrowser, cancellationToken);
            var secondCookies = new CookieContainer();
            using var secondBrowser = host.CreateClient(secondCookies);
            var second = await IssueTokensAsync(secondBrowser, cancellationToken);
            Assert.NotEqual(first.SessionId, second.SessionId);

            var snapshots = host.Services.GetRequiredService<ISessionService>().ListActive("usr_admin_club");
            var firstSnapshot = snapshots.Single(candidate => candidate.SessionId == first.SessionId);
            var secondSnapshot = snapshots.Single(candidate => candidate.SessionId == second.SessionId);
            Assert.NotNull(firstSnapshot.BrowserId);
            Assert.NotNull(secondSnapshot.BrowserId);
            Assert.NotEqual(firstSnapshot.BrowserId, secondSnapshot.BrowserId);

            using var firstResponse = await firstBrowser.GetAsync(MePath, cancellationToken);
            using var firstBody = JsonDocument.Parse(await firstResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(first.SessionId, firstBody.RootElement.GetProperty("sessionId").GetString());
            using var secondResponse = await secondBrowser.GetAsync(MePath, cancellationToken);
            using var secondBody = JsonDocument.Parse(await secondResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(second.SessionId, secondBody.RootElement.GetProperty("sessionId").GetString());
        }

        [Fact]
        public async Task DedicatedCookieUsesSidNotBrowserIdOrLatestSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var first = await IssueTokensAsync(browser, cancellationToken);
            var firstCookieValue = GetCookie(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            var second = await IssueTokensAsync(browser, cancellationToken);
            var secondCookieValue = GetCookie(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            Assert.NotEqual(first.SessionId, second.SessionId);
            Assert.NotEqual(firstCookieValue, secondCookieValue);

            var snapshots = host.Services.GetRequiredService<ISessionService>().ListActive("usr_admin_club");
            var firstSnapshot = snapshots.Single(candidate => candidate.SessionId == first.SessionId);
            var secondSnapshot = snapshots.Single(candidate => candidate.SessionId == second.SessionId);
            Assert.Equal(firstSnapshot.BrowserId, secondSnapshot.BrowserId);
            Assert.NotNull(firstSnapshot.BrowserId);

            SetCookie(cookies, browser, Constants.SessionCookie.Name, firstCookieValue);
            using (var firstResponse = await browser.GetAsync(MePath, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
                using var body = JsonDocument.Parse(await firstResponse.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(first.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }

            SetCookie(cookies, browser, Constants.SessionCookie.Name, secondCookieValue);
            using (var secondResponse = await browser.GetAsync(MePath, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
                using var body = JsonDocument.Parse(await secondResponse.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(second.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }
        }

        [Fact]
        public async Task DedicatedCookieValidationDoesNotSearchByBrowserId()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                mapCurrentIdentity: true,
                configureServices: services =>
                {
                    services.RemoveAll<ISessionService>();
                    services.AddSingleton<ISessionService>(provider => new BrowserLookupForbiddenSessionService(
                        new SessionService(
                            provider.GetRequiredService<IOptions<SessionSettings>>(),
                            provider.GetRequiredService<TimeProvider>())));
                });
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var response = await host.Client.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(issued.SessionId, body.RootElement.GetProperty("sessionId").GetString());
        }

        [Fact]
        public async Task TamperedDedicatedSessionCookieIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            await IssueTokensAsync(browser, cancellationToken);
            var value = GetCookie(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            var tampered = string.Concat(
                value.AsSpan(0, value.Length - 1),
                value[^1] == 'A' ? "B" : "A");
            cookies.SetCookies(
                browser.BaseAddress!,
                $"{Constants.SessionCookie.Name}={tampered}; path=/");

            using var response = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task CookieSessionsAreIsolatedByUserAndBrowser()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);

            var firstCookies = new CookieContainer();
            using var firstBrowser = host.CreateClient(firstCookies);
            var first = await IssueTokensAsync(firstBrowser, cancellationToken, "admin.club");

            var secondCookies = new CookieContainer();
            using var secondBrowser = host.CreateClient(secondCookies);
            var second = await IssueTokensAsync(secondBrowser, cancellationToken, "coach.ana");
            Assert.NotEqual(first.SessionId, second.SessionId);

            using var firstResponse = await firstBrowser.GetAsync(MePath, cancellationToken);
            using var firstBody = JsonDocument.Parse(await firstResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("usr_admin_club", firstBody.RootElement.GetProperty("userId").GetString());
            Assert.Equal(first.SessionId, firstBody.RootElement.GetProperty("sessionId").GetString());

            using var secondResponse = await secondBrowser.GetAsync(MePath, cancellationToken);
            using var secondBody = JsonDocument.Parse(await secondResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("usr_coach_ana", secondBody.RootElement.GetProperty("userId").GetString());
            Assert.Equal(second.SessionId, secondBody.RootElement.GetProperty("sessionId").GetString());
        }

        [Fact]
        public async Task CookieSessionsAreIsolatedByOAuthClient()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);

            var firstCookies = new CookieContainer();
            using var firstBrowser = host.CreateClient(firstCookies);
            var first = await IssueTokensAsync(firstBrowser, cancellationToken, "admin.club");

            var secondCookies = new CookieContainer();
            using var secondBrowser = host.CreateClient(secondCookies);
            var second = await IssueTokensAsync(
                secondBrowser,
                cancellationToken,
                "admin.club",
                "g3-web",
                "https://localhost:5173/auth/callback");
            Assert.NotEqual(first.SessionId, second.SessionId);

            using var secondResponse = await secondBrowser.GetAsync(MePath, cancellationToken);
            using var secondBody = JsonDocument.Parse(await secondResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(second.SessionId, secondBody.RootElement.GetProperty("sessionId").GetString());
            Assert.Equal("usr_admin_club", secondBody.RootElement.GetProperty("userId").GetString());
        }

        [Fact]
        public async Task InvalidBearerWithValidDedicatedCookieIsRejectedWithoutFallback()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            await IssueTokensAsync(browser, cancellationToken);
            Assert.False(string.IsNullOrWhiteSpace(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name)));

            using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token-invalido");
            using var response = await browser.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task LogoutRevokesAndClearsTheDedicatedSessionCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);

            using var initial = await browser.GetAsync("/connect/logout", cancellationToken);
            Assert.Equal(HttpStatusCode.Found, initial.StatusCode);
            using var confirmation = await browser.GetAsync(initial.Headers.Location, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            var fields = ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
            using var completed = await browser.PostAsync(
                "/connect/logout",
                new FormUrlEncodedContent(fields),
                cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);

            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using var response = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace(issued.SessionId));
        }

        [Fact]
        public async Task ApiRevocationInvalidatesTheDedicatedSessionCookie()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var issued = await IssueTokensAsync(host.Client, cancellationToken);

            using var api = host.CreateClient();
            using var request = new HttpRequestMessage(
                HttpMethod.Delete,
                $"/api/v1/identity/sessions/{Uri.EscapeDataString(issued.SessionId)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issued.AccessToken);
            using var revoked = await api.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);

            using var response = await host.Client.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task LogoutOfPersonaADoesNotClearActiveDedicatedCookieOfPersonaB()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var personaA = await IssueTokensAsync(browser, cancellationToken, "admin.club");
            var ssoCookieA = GetCookie(cookies, browser.BaseAddress!, Constants.Antiforgery.SessionCookieName);

            // El mismo navegador cambia a otra persona; la cookie dedicada de B sustituye a la de A.
            RemoveCookie(cookies, browser, Constants.Antiforgery.SessionCookieName);
            var personaB = await IssueTokensAsync(browser, cancellationToken, "coach.ana");
            var dedicatedCookieB = GetCookie(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            Assert.NotEqual(personaA.SessionId, personaB.SessionId);

            // Se restaura la SSO de A para iniciar su logout. La cookie dedicada de B
            // permanece activa y vuelve a estar presente al completar la confirmación,
            // como ocurriría si otra pestaña del mismo navegador la conserva.
            SetCookie(cookies, browser, Constants.Antiforgery.SessionCookieName, ssoCookieA);
            RemoveCookie(cookies, browser, Constants.SessionCookie.Name);
            var fields = await StartLogoutFieldsAsync(browser, cancellationToken);
            SetCookie(cookies, browser, Constants.SessionCookie.Name, dedicatedCookieB);

            using var completed = await browser.PostAsync(
                "/connect/logout",
                new FormUrlEncodedContent(fields),
                cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
            AssertNoDedicatedSetCookie(completed);
            Assert.Equal(
                dedicatedCookieB,
                GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));

            using var me = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal("usr_coach_ana", body.RootElement.GetProperty("userId").GetString());
            Assert.Equal(personaB.SessionId, body.RootElement.GetProperty("sessionId").GetString());

            using var revokedRefresh = await RenewAsync(browser, personaA.RefreshToken!, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, revokedRefresh.StatusCode);
        }

        [Fact]
        public async Task LogoutSelectorKeepsDedicatedCookieForRemainingConcurrentSessionAndClearsItOnLastLogout()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var first = await IssueTokensAsync(browser, cancellationToken);
            var second = await IssueTokensAsync(browser, cancellationToken);
            Assert.NotEqual(first.SessionId, second.SessionId);

            using (var me = await browser.GetAsync(MePath, cancellationToken))
            {
                using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(second.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }

            var firstLogoutFields = await StartLogoutFieldsAsync(browser, cancellationToken);
            firstLogoutFields["sessionId"] = first.SessionId;
            using (var completed = await browser.PostAsync(
                "/connect/logout",
                new FormUrlEncodedContent(firstLogoutFields),
                cancellationToken))
            {
                Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
                AssertNoDedicatedSetCookie(completed);
            }

            Assert.NotNull(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using (var me = await browser.GetAsync(MePath, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.OK, me.StatusCode);
                using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(second.SessionId, body.RootElement.GetProperty("sessionId").GetString());
            }

            var lastLogoutFields = await StartLogoutFieldsAsync(browser, cancellationToken);
            lastLogoutFields["sessionId"] = second.SessionId;
            using (var completed = await browser.PostAsync(
                "/connect/logout",
                new FormUrlEncodedContent(lastLogoutFields),
                cancellationToken))
            {
                Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
                Assert.True(HasDeletedDedicatedCookie(completed));
            }

            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));
            using var after = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        }

        [Fact]
        public async Task RevocationEndpointClearsUnreadableDedicatedCookieWithoutReusingTheRevokedSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken, mapCurrentIdentity: true);
            var cookies = new CookieContainer();
            using var browser = host.CreateClient(cookies);
            var issued = await IssueTokensAsync(browser, cancellationToken);
            var value = GetCookie(cookies, browser.BaseAddress!, Constants.SessionCookie.Name);
            var tampered = string.Concat(
                value.AsSpan(0, value.Length - 1),
                value[^1] == 'A' ? "B" : "A");
            SetCookie(cookies, browser, Constants.SessionCookie.Name, tampered);
            RemoveCookie(cookies, browser, Constants.Antiforgery.SessionCookieName);

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/logout");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issued.AccessToken);
            using var response = await browser.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.True(HasDeletedDedicatedCookie(response));
            Assert.Null(GetCookieOrNull(cookies, browser.BaseAddress!, Constants.SessionCookie.Name));

            using var me = await browser.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
            using var recycled = await RenewAsync(browser, issued.RefreshToken!, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, recycled.StatusCode);
        }

        private static async Task<Dictionary<string, string>> StartLogoutFieldsAsync(
            HttpClient browser,
            CancellationToken cancellationToken)
        {
            using var initial = await browser.GetAsync("/connect/logout", cancellationToken);
            Assert.Equal(HttpStatusCode.Found, initial.StatusCode);
            using var confirmation = await browser.GetAsync(initial.Headers.Location, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
            return ExtractFields(await confirmation.Content.ReadAsStringAsync(cancellationToken));
        }

        private static Task<HttpResponseMessage> RenewAsync(
            HttpClient client,
            string refreshToken,
            CancellationToken cancellationToken) =>
            client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = MockClients.ClientId,
                    ["refresh_token"] = refreshToken,
                }),
                cancellationToken);

        private static async Task<IssuedTokens> IssueTokensAsync(
            HttpClient client,
            CancellationToken cancellationToken,
            string personaKey = "admin.club",
            string clientId = MockClients.ClientId,
            string redirectUri = MockClients.RedirectUri)
        {
            const string verifier = "verificador-pkce-cookie-sesion-dedicada-123456789";
            var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var scope = string.Equals(clientId, MockClients.ClientId, StringComparison.Ordinal)
                ? "openid%20identity.api%20offline_access"
                : "openid%20identity.api";
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope={scope}&nonce=cookie-session-nonce&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            var target = Resolve(client, authorize.Headers.Location);
            if (string.Equals(target.AbsolutePath, "/connect/authorize", StringComparison.Ordinal))
            {
                using var cached = await client.GetAsync(target, cancellationToken);
                target = Resolve(client, cached.Headers.Location);
            }

            if (string.Equals(target.AbsolutePath, "/identity/select-persona", StringComparison.Ordinal))
            {
                var query = QueryHelpers.ParseQuery(target.Query);
                using var selector = await client.GetAsync(target.PathAndQuery, cancellationToken);
                var antiforgery = ExtractAttribute(
                    await selector.Content.ReadAsStringAsync(cancellationToken),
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
                target = Resolve(client, selection.Headers.Location);
            }

            if (string.Equals(target.AbsolutePath, "/connect/authorize", StringComparison.Ordinal))
            {
                using var completedAuthorization = await client.GetAsync(target, cancellationToken);
                Assert.Equal(HttpStatusCode.Redirect, completedAuthorization.StatusCode);
                target = Resolve(client, completedAuthorization.Headers.Location);
            }

            if (!string.Equals(target.GetLeftPart(UriPartial.Path), redirectUri, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("La autorización no devolvió el callback registrado.");
            }

            var code = QueryHelpers.ParseQuery(target.Query)["code"].ToString();
            using var tokenResponse = await client.PostAsync(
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
            Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
            using var tokens = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
            var idToken = tokens.RootElement.GetProperty("id_token").GetString()
                ?? throw new InvalidOperationException("La respuesta no incluyó id_token.");
            return new IssuedTokens(
                tokens.RootElement.GetProperty("access_token").GetString()
                    ?? throw new InvalidOperationException("La respuesta no incluyó access_token."),
                idToken,
                ReadSessionId(idToken),
                tokens.RootElement.TryGetProperty("refresh_token", out var refreshToken)
                    ? refreshToken.GetString()
                    : null);
        }

        private static Uri Resolve(HttpClient client, Uri? location)
        {
            if (location is null)
            {
                throw new InvalidOperationException("La respuesta no incluyó Location.");
            }

            return location.IsAbsoluteUri ? location : new Uri(client.BaseAddress!, location);
        }

        private static string ReadSessionId(string idToken)
        {
            var parts = idToken.Split('.');
            Assert.Equal(3, parts.Length);
            using var payload = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
            return payload.RootElement.GetProperty("sid").GetString()
                ?? throw new InvalidOperationException("El ID token no contiene sid.");
        }

        private static string GetCookie(CookieContainer cookies, Uri baseAddress, string name) =>
            GetCookieOrNull(cookies, baseAddress, name)
            ?? throw new InvalidOperationException($"No se encontró la cookie {name}.");

        private static Cookie GetCookieObject(CookieContainer cookies, Uri baseAddress, string name) =>
            cookies.GetCookies(baseAddress)
                .Cast<Cookie>()
                .FirstOrDefault(cookie => string.Equals(cookie.Name, name, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"No se encontró la cookie {name}.");

        private static string? GetCookieOrNull(CookieContainer cookies, Uri baseAddress, string name) =>
            cookies.GetCookies(baseAddress)
                .Cast<Cookie>()
                .FirstOrDefault(cookie => string.Equals(cookie.Name, name, StringComparison.Ordinal))
                ?.Value;

        private static void RemoveCookie(CookieContainer cookies, HttpClient client, string name) =>
            cookies.SetCookies(
                client.BaseAddress!,
                $"{name}=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT");

        private static void SetCookie(CookieContainer cookies, HttpClient client, string name, string value) =>
            cookies.SetCookies(
                client.BaseAddress!,
                $"{name}={value}; path=/; secure; httponly");

        private static void AssertNoDedicatedSetCookie(HttpResponseMessage response)
        {
            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                Assert.DoesNotContain(
                    cookies,
                    cookie => cookie.StartsWith(Constants.SessionCookie.Name + "=", StringComparison.Ordinal));
            }
        }

        private static bool HasDeletedDedicatedCookie(HttpResponseMessage response) =>
            response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(cookie =>
                cookie.StartsWith(Constants.SessionCookie.Name + "=", StringComparison.Ordinal)
                && cookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

        private static string ExtractAttribute(string html, string attribute)
        {
            var marker = $"{attribute}=\"";
            var start = html.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidOperationException($"No se encontró el atributo {attribute}.");
            }

            start += marker.Length;
            var end = html.IndexOf('"', start);
            if (end < 0)
            {
                throw new InvalidOperationException($"El atributo {attribute} no está bien formado.");
            }

            return System.Net.WebUtility.HtmlDecode(html[start..end]);
        }

        private static Dictionary<string, string> ExtractFields(string html)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            const string marker = "<input type=\"hidden\" name=\"";
            var offset = 0;
            while ((offset = html.IndexOf(marker, offset, StringComparison.Ordinal)) >= 0)
            {
                var nameStart = offset + marker.Length;
                var nameEnd = html.IndexOf('"', nameStart);
                const string valueMarker = " value=\"";
                var valueStart = html.IndexOf(valueMarker, nameEnd, StringComparison.Ordinal) + valueMarker.Length;
                var valueEnd = html.IndexOf('"', valueStart);
                result[System.Net.WebUtility.HtmlDecode(html[nameStart..nameEnd])] =
                    System.Net.WebUtility.HtmlDecode(html[valueStart..valueEnd]);
                offset = valueEnd + 1;
            }

            return result;
        }

        private sealed record IssuedTokens(
            string AccessToken,
            string IdToken,
            string SessionId,
            string? RefreshToken);

        private sealed class BrowserLookupForbiddenSessionService : ISessionService
        {
            private readonly ISessionService _inner;

            internal BrowserLookupForbiddenSessionService(ISessionService inner) => _inner = inner;

            public SessionSnapshot Create(
                string sessionId,
                string userId,
                string clientId,
                IReadOnlyList<string> authenticationMethods,
                string deviceLabel,
                string? browserId = null) =>
                _inner.Create(sessionId, userId, clientId, authenticationMethods, deviceLabel, browserId);

            public IReadOnlyList<SessionSnapshot> ListActive(string userId) => _inner.ListActive(userId);

            public IReadOnlyList<SessionSnapshot> ListActiveForBrowser(string userId, string browserId) =>
                throw new InvalidOperationException("La validación de la cookie dedicada no debe resolver sesiones por browser_id.");

            public bool IsSessionOwnedByBrowser(string userId, string browserId, string sessionId) =>
                throw new InvalidOperationException("La validación de la cookie dedicada no debe resolver sesiones por browser_id.");

            public SessionMutationResult RevokeForBrowser(string userId, string browserId, string sessionId, string reason) =>
                throw new InvalidOperationException("La validación de la cookie dedicada no debe resolver sesiones por browser_id.");

            public bool Touch(string sessionId) => _inner.Touch(sessionId);

            public SessionMutationResult Revoke(string userId, string sessionId, string reason) =>
                _inner.Revoke(userId, sessionId, reason);

            public int RevokeAll(string userId, string currentSessionId, bool keepCurrentSession, string reason) =>
                _inner.RevokeAll(userId, currentSessionId, keepCurrentSession, reason);

            public bool LinkRefreshToken(string sessionId, string tokenId) =>
                _inner.LinkRefreshToken(sessionId, tokenId);

            public bool RotateRefreshToken(string sessionId, string previousTokenId, string nextTokenId) =>
                _inner.RotateRefreshToken(sessionId, previousTokenId, nextTokenId);

            public bool IsRefreshTokenActive(string sessionId, string tokenId) =>
                _inner.IsRefreshTokenActive(sessionId, tokenId);
        }

        private sealed class MutableTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            internal MutableTimeProvider(DateTimeOffset now) => _now = now;

            public override DateTimeOffset GetUtcNow() => _now;

            internal void Advance(TimeSpan value) => _now = _now.Add(value);
        }
    }
}
