using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Models;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Regresiones de la cookie de sesión dedicada de la API (diseño C de DEV2).
    /// </summary>
    public sealed class DedicatedSessionCookieTests
    {
        private const string MePath = "/api/v1/identity/me";
        private const string IdentityScope = "openid%20identity.api";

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
            var issued = await IssueTokensAsync(host.Client, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync(MePath, cancellationToken)).StatusCode);

            time.Advance(TimeSpan.FromMinutes(31));

            using var response = await host.Client.GetAsync(MePath, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace(issued.SessionId));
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

        private static async Task<IssuedTokens> IssueTokensAsync(
            HttpClient client,
            CancellationToken cancellationToken,
            string personaKey = "admin.club",
            string clientId = MockClients.ClientId,
            string redirectUri = MockClients.RedirectUri)
        {
            const string verifier = "verificador-pkce-cookie-sesion-dedicada-123456789";
            var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope={IdentityScope}&nonce=cookie-session-nonce&code_challenge={challenge}&code_challenge_method=S256",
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

            if (!string.Equals(target.AbsolutePath, "/connect/authorize", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("La autorización no volvió al endpoint esperado.");
            }

            using var completedAuthorization = await client.GetAsync(target, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, completedAuthorization.StatusCode);
            var callback = Resolve(client, completedAuthorization.Headers.Location);
            if (!string.Equals(callback.GetLeftPart(UriPartial.Path), redirectUri, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("La autorización no devolvió el callback registrado.");
            }

            var code = QueryHelpers.ParseQuery(callback.Query)["code"].ToString();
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
                ReadSessionId(idToken));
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

        private static string? GetCookieOrNull(CookieContainer cookies, Uri baseAddress, string name) =>
            cookies.GetCookies(baseAddress)
                .Cast<Cookie>()
                .FirstOrDefault(cookie => string.Equals(cookie.Name, name, StringComparison.Ordinal))
                ?.Value;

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
            string SessionId);

        private sealed class MutableTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            internal MutableTimeProvider(DateTimeOffset now) => _now = now;

            public override DateTimeOffset GetUtcNow() => _now;

            internal void Advance(TimeSpan value) => _now = _now.Add(value);
        }
    }
}
