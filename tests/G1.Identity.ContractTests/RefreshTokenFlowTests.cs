using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba el ciclo de emisión y rotación de refresh tokens mediante los endpoints OIDC reales.
    /// </summary>
    public sealed class RefreshTokenFlowTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task CodeExchangeUsesPermissionsCurrentAtExchange(bool grantAfterAuthorization)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(ct);
            using var scope = host.Services.CreateScope();
            var assignments = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();
            const string userId = "usr_admin_club";
            const string permission = "identity.admin";
            if (grantAfterAuthorization)
            {
                Assert.True((await assignments.RevokeAsync(userId, permission, "system", "corr_initial", ct)).Succeeded);
            }

            using var response = await IssueTokenResponseAsync(host, host.Client, ct, async () =>
            {
                var result = grantAfterAuthorization
                    ? await assignments.GrantAsync(userId, permission, "system", "corr_change", ct)
                    : await assignments.RevokeAsync(userId, permission, "system", "corr_change", ct);
                Assert.True(result.Succeeded);
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var access = ReadJwtPayload(document.RootElement.GetProperty("access_token").GetString()!);
            Assert.Equal(grantAfterAuthorization, ReadPermissions(access).Contains(permission, StringComparer.Ordinal));
        }

        [Fact]
        public async Task IssuanceAndRefreshReflectDirectPermissionChanges()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(ct, mapCurrentIdentity: true);
            using var scope = host.Services.CreateScope();
            var assignments = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();
            const string userId = "usr_admin_club";
            const string permission = "identity.admin";
            Assert.True((await assignments.RevokeAsync(userId, permission, "system", "corr_initial", ct)).Succeeded);

            var original = await IssueTokensAsync(host, ct);
            Assert.DoesNotContain(permission, ReadPermissions(ReadJwtPayload(original.AccessToken)));
            Assert.False(ReadJwtPayload(original.IdToken).TryGetProperty("permissions", out _));

            Assert.True((await assignments.GrantAsync(userId, permission, "system", "corr_grant", ct)).Succeeded);
            var granted = await RenewAsync(original.RefreshToken);
            var grantedAccess = granted.GetProperty("access_token").GetString()!;
            Assert.Contains(permission, ReadPermissions(ReadJwtPayload(grantedAccess)));
            await AssertCurrentIdentityAsync(grantedAccess);

            Assert.True((await assignments.RevokeAsync(userId, permission, "system", "corr_revoke", ct)).Succeeded);
            var revoked = await RenewAsync(granted.GetProperty("refresh_token").GetString()!);
            var revokedAccess = revoked.GetProperty("access_token").GetString()!;
            Assert.DoesNotContain(permission, ReadPermissions(ReadJwtPayload(revokedAccess)));
            Assert.Contains(permission, ReadPermissions(ReadJwtPayload(grantedAccess)));
            await AssertCurrentIdentityAsync(revokedAccess);

            async Task<JsonElement> RenewAsync(string refreshToken)
            {
                using var response = await host.Client.PostAsync("/connect/token", new FormUrlEncodedContent(
                    new Dictionary<string, string>
                    {
                        ["grant_type"] = "refresh_token",
                        ["client_id"] = MockClients.ClientId,
                        ["refresh_token"] = refreshToken,
                    }), ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                return document.RootElement.Clone();
            }

            async Task AssertCurrentIdentityAsync(string accessToken)
            {
                using var client = host.CreateClient();
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/me");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                using var response = await client.SendAsync(request, ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                Assert.Equal(ReadPermissions(document.RootElement).Order(), ReadPermissions(ReadJwtPayload(accessToken)).Order());
            }

        }

        /// <summary>
        /// Demuestra D-022 con un permiso vigente de la 2.0.0: el JWT anterior conserva sus
        /// claims, `/me` y la nueva emisión reflejan la revocación y la sesión/refresh siguen activos.
        /// </summary>
        [Fact]
        public async Task PermissionRevocationKeepsIssuedJwtAndSessionButNewEmissionAndMeExcludePermission()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(ct, mapCurrentIdentity: true);
            using var scope = host.Services.CreateScope();
            var assignments = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();
            const string userId = "usr_admin_club";
            const string permission = Constants.Permissions.UserLookup;

            var issued = await IssueTokensAsync(host, ct);
            Assert.Contains(permission, ReadPermissions(ReadJwtPayload(issued.AccessToken)));

            var sessions = host.Services.GetRequiredService<ISessionService>();
            Assert.Contains(sessions.ListActive(userId), session => session.SessionId == issued.SessionId);

            var revoked = await assignments.RevokeAsync(
                userId, permission, "system", "corr-d022-permission", ct);
            Assert.True(revoked.Succeeded);

            // El JWT anterior conserva el claim y sigue siendo aceptado por el host.
            Assert.Contains(permission, ReadPermissions(ReadJwtPayload(issued.AccessToken)));
            await AssertMePermissionsAsync(host, issued.AccessToken, permission, shouldContain: false, ct);

            // Nueva emisión real mediante refresh: excluye el permiso revocado.
            using var renewal = await RenewAsync(host, issued.RefreshToken, ct);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
            using var renewalBody = JsonDocument.Parse(await renewal.Content.ReadAsStringAsync(ct));
            var renewedAccess = renewalBody.RootElement.GetProperty("access_token").GetString()!;
            var renewedRefresh = renewalBody.RootElement.GetProperty("refresh_token").GetString()!;
            Assert.DoesNotContain(permission, ReadPermissions(ReadJwtPayload(renewedAccess)));
            Assert.NotEqual(issued.RefreshToken, renewedRefresh);
            await AssertMePermissionsAsync(host, renewedAccess, permission, shouldContain: false, ct);

            // La revocación es de permiso, no de sesión: el refresh rotado sigue activo.
            Assert.Contains(sessions.ListActive(userId), session => session.SessionId == issued.SessionId);
            var refreshId = await FindActiveRefreshTokenIdAsync(
                scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>(),
                sessions,
                issued.SessionId,
                ct);
            Assert.False(string.IsNullOrWhiteSpace(refreshId));
            Assert.True(sessions.IsRefreshTokenActive(issued.SessionId, refreshId));
        }

        private static async Task AssertMePermissionsAsync(
            TokenValidationTests.OidcHost host,
            string accessToken,
            string permission,
            bool shouldContain,
            CancellationToken cancellationToken)
        {
            using var client = host.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/me");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await client.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var permissions = ReadPermissions(document.RootElement);
            if (shouldContain)
            {
                Assert.Contains(permission, permissions);
            }
            else
            {
                Assert.DoesNotContain(permission, permissions);
            }
        }

        /// <summary>
        /// Emite un refresh token, lo rota y comprueba que el anterior deja de ser utilizable.
        /// </summary>
        [Fact]
        public async Task RefreshTokenIsLinkedRotatedAndCannotBeReused()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);

            var sessions = host.Services.GetRequiredService<ISessionService>();
            var tokens = host.Services.GetRequiredService<IOpenIddictTokenManager>();
            var initialTokenId = await FindActiveRefreshTokenIdAsync(tokens, sessions, issued.SessionId, cancellationToken);
            Assert.False(string.IsNullOrWhiteSpace(initialTokenId));
            Assert.True(sessions.IsRefreshTokenActive(issued.SessionId, initialTokenId));

            using var renewalResponse = await host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = MockClients.ClientId,
                    ["refresh_token"] = issued.RefreshToken,
                }),
                cancellationToken);

            Assert.Equal(HttpStatusCode.OK, renewalResponse.StatusCode);
            using var renewed = JsonDocument.Parse(await renewalResponse.Content.ReadAsStringAsync(cancellationToken));
            var nextRefreshToken = renewed.RootElement.GetProperty("refresh_token").GetString();
            var nextAccessToken = renewed.RootElement.GetProperty("access_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(nextRefreshToken));
            Assert.False(string.IsNullOrWhiteSpace(nextAccessToken));
            Assert.NotEqual(issued.RefreshToken, nextRefreshToken);

            var nextTokenId = await FindActiveRefreshTokenIdAsync(tokens, sessions, issued.SessionId, cancellationToken);
            Assert.False(string.IsNullOrWhiteSpace(nextTokenId));
            Assert.NotEqual(initialTokenId, nextTokenId);
            Assert.False(sessions.IsRefreshTokenActive(issued.SessionId, initialTokenId));
            Assert.True(sessions.IsRefreshTokenActive(issued.SessionId, nextTokenId));

            using var reuseResponse = await host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = MockClients.ClientId,
                    ["refresh_token"] = issued.RefreshToken,
                }),
                cancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, reuseResponse.StatusCode);
            using var reuse = JsonDocument.Parse(await reuseResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(OpenIddictConstants.Errors.InvalidGrant, reuse.RootElement.GetProperty("error").GetString());
        }

        [Fact]
        public async Task ConcurrentRefreshTokenRenewalsAllowOnlyOneSuccess()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);

            var first = RenewAsync(host, issued.RefreshToken, cancellationToken);
            var second = RenewAsync(host, issued.RefreshToken, cancellationToken);
            await Task.WhenAll(first, second);

            var responses = new[] { await first, await second };
            var winner = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
            using var winnerBody = JsonDocument.Parse(await winner.Content.ReadAsStringAsync(cancellationToken));
            var winnerRefreshToken = winnerBody.RootElement.GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(winnerRefreshToken));
            foreach (var response in responses)
            {
                response.Dispose();
            }

            using var followUp = await RenewAsync(host, winnerRefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, followUp.StatusCode);
        }

        [Fact]
        public async Task RevokedSessionCannotRenewRefreshToken()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);
            var sessions = host.Services.GetRequiredService<ISessionService>();
            Assert.Equal(G1.Identity.Mock.Models.SessionMutationResult.Revoked, sessions.Revoke("usr_admin_club", issued.SessionId, "test"));

            using var response = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(OpenIddictConstants.Errors.InvalidGrant, body.RootElement.GetProperty("error").GetString());
        }

        [Fact]
        public async Task InvalidRefreshTokenIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);

            using var response = await RenewAsync(host, "invalid-refresh-token", cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(OpenIddictConstants.Errors.InvalidGrant, body.RootElement.GetProperty("error").GetString());
        }

        [Fact]
        public async Task RenewalPreservesIdentityClaimsScopesAndAudienceAndChangesAccessTokenJti()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);

            using var response = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var renewedAccessToken = body.RootElement.GetProperty("access_token").GetString();
            var renewedIdToken = body.RootElement.GetProperty("id_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(renewedAccessToken));
            Assert.False(string.IsNullOrWhiteSpace(renewedIdToken));
            var before = ReadJwtPayload(issued.AccessToken);
            var after = ReadJwtPayload(renewedAccessToken);
            var originalIdentity = ReadJwtPayload(issued.IdToken);
            var renewedIdentity = ReadJwtPayload(renewedIdToken);

            Assert.Equal(before.GetProperty("sid").GetString(), after.GetProperty("sid").GetString());
            Assert.Equal(before.GetProperty("sub").GetString(), after.GetProperty("sub").GetString());
            Assert.Equal(originalIdentity.GetProperty("sid").GetString(), renewedIdentity.GetProperty("sid").GetString());
            Assert.Equal(originalIdentity.GetProperty("sub").GetString(), renewedIdentity.GetProperty("sub").GetString());
            Assert.Equal(originalIdentity.GetProperty("auth_time").GetInt64(), renewedIdentity.GetProperty("auth_time").GetInt64());
            Assert.Equal(before.GetProperty("email_verified").GetString(), after.GetProperty("email_verified").GetString());
            Assert.Equal(before.GetProperty("email").GetString(), after.GetProperty("email").GetString());
            Assert.Equal(originalIdentity.GetProperty("email_verified").GetString(), renewedIdentity.GetProperty("email_verified").GetString());
            Assert.Equal(originalIdentity.GetProperty("email").GetString(), renewedIdentity.GetProperty("email").GetString());
            Assert.NotEqual(before.GetProperty("jti").GetString(), after.GetProperty("jti").GetString());
            Assert.Equal(before.GetProperty("aud").GetString(), after.GetProperty("aud").GetString());
            Assert.Equal("openid profile email identity.api offline_access", body.RootElement.GetProperty("scope").GetString());
        }

        [Fact]
        public async Task RefreshWithoutEmailScopeKeepsEmailClaimsAbsentAndPreservesMandatoryClaimsAndDirectPermissions()
        {
            const string scopes = "openid profile identity.api offline_access";
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var initialResponse = await IssueTokenResponseAsync(
                host,
                host.Client,
                cancellationToken,
                scope: scopes);
            Assert.Equal(HttpStatusCode.OK, initialResponse.StatusCode);
            using var initialBody = JsonDocument.Parse(await initialResponse.Content.ReadAsStringAsync(cancellationToken));
            var initialAccess = ReadJwtPayload(initialBody.RootElement.GetProperty("access_token").GetString()!);
            var initialIdentity = ReadJwtPayload(initialBody.RootElement.GetProperty("id_token").GetString()!);
            Assert.Equal(scopes, initialBody.RootElement.GetProperty("scope").GetString());
            Assert.False(initialAccess.TryGetProperty("email", out _));
            Assert.False(initialAccess.TryGetProperty("email_verified", out _));
            Assert.False(initialIdentity.TryGetProperty("email", out _));
            Assert.False(initialIdentity.TryGetProperty("email_verified", out _));
            Assert.Equal("usr_admin_club", initialAccess.GetProperty("sub").GetString());
            Assert.Equal("usr_admin_club", initialIdentity.GetProperty("sub").GetString());
            Assert.True(initialAccess.TryGetProperty("sid", out _));
            Assert.True(initialAccess.TryGetProperty("role", out _));
            Assert.Contains(Constants.Permissions.IdentityAdmin, ReadPermissions(initialAccess));
            Assert.True(initialIdentity.TryGetProperty("auth_time", out _));
            var refreshToken = initialBody.RootElement.GetProperty("refresh_token").GetString()!;

            using var renewal = await RenewAsync(host, refreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
            using var renewedBody = JsonDocument.Parse(await renewal.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(scopes, renewedBody.RootElement.GetProperty("scope").GetString());
            var renewedAccess = ReadJwtPayload(renewedBody.RootElement.GetProperty("access_token").GetString()!);
            var renewedIdentity = ReadJwtPayload(renewedBody.RootElement.GetProperty("id_token").GetString()!);
            Assert.False(renewedAccess.TryGetProperty("email", out _));
            Assert.False(renewedAccess.TryGetProperty("email_verified", out _));
            Assert.False(renewedIdentity.TryGetProperty("email", out _));
            Assert.False(renewedIdentity.TryGetProperty("email_verified", out _));
            Assert.Equal("usr_admin_club", renewedAccess.GetProperty("sub").GetString());
            Assert.Equal("usr_admin_club", renewedIdentity.GetProperty("sub").GetString());
            Assert.Equal(initialAccess.GetProperty("sid").GetString(), renewedAccess.GetProperty("sid").GetString());
            Assert.Equal(initialIdentity.GetProperty("sid").GetString(), renewedIdentity.GetProperty("sid").GetString());
            Assert.True(renewedAccess.TryGetProperty("role", out _));
            Assert.Contains(Constants.Permissions.IdentityAdmin, ReadPermissions(renewedAccess));
            Assert.NotEqual(
                initialAccess.GetProperty("jti").GetString(),
                renewedAccess.GetProperty("jti").GetString());
            Assert.True(renewedIdentity.TryGetProperty("auth_time", out _));
        }

        [Fact]
        public async Task IdleSessionCannotRenewRefreshToken()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                clock,
                configuration: new Dictionary<string, string?>
                {
                    ["Identity:Session:IdleTimeout"] = "00:01:00",
                    ["Identity:Session:AbsoluteTimeout"] = "00:05:00",
                });
            var issued = await IssueTokensAsync(host, cancellationToken);
            clock.Advance(TimeSpan.FromMinutes(2));

            using var response = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(response, cancellationToken);
        }

        [Fact]
        public async Task AbsoluteSessionDurationCannotBeExtendedByRenewals()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                clock,
                configuration: new Dictionary<string, string?>
                {
                    ["Identity:Session:IdleTimeout"] = "00:02:00",
                    ["Identity:Session:AbsoluteTimeout"] = "00:03:00",
                });
            var issued = await IssueTokensAsync(host, cancellationToken);
            clock.Advance(TimeSpan.FromMinutes(1));
            using var first = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            using var firstBody = JsonDocument.Parse(await first.Content.ReadAsStringAsync(cancellationToken));
            var next = firstBody.RootElement.GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(next));
            clock.Advance(TimeSpan.FromMinutes(3));

            using var expired = await RenewAsync(host, next, cancellationToken);
            await AssertInvalidGrantAsync(expired, cancellationToken);
        }

        [Fact]
        public async Task ExpiredRefreshTokenIsRejected()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                clock,
                configuration: new Dictionary<string, string?>
                {
                    ["Identity:Lifetimes:RefreshToken"] = "00:01:00",
                });
            var issued = await IssueTokensAsync(host, cancellationToken);
            clock.Advance(TimeSpan.FromMinutes(2));

            using var response = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(response, cancellationToken);
        }

        [Fact]
        public async Task FailedInitialLinkRevokesGeneratedRefreshTokenAndReturnsInvalidGrant()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configureServices: services => ReplaceSessionService(services, failLink: true));

            using var response = await IssueTokenResponseAsync(host, cancellationToken);
            await AssertInvalidGrantAsync(response, cancellationToken);
            Assert.Empty(await GetValidRefreshTokenIdsAsync(host.Services.GetRequiredService<IOpenIddictTokenManager>(), cancellationToken));
        }

        [Fact]
        public async Task FailedRotationRevokesOnlyGeneratedRefreshTokenAndPreservesPreviousToken()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);
            var sessions = host.Services.GetRequiredService<ISessionService>();
            var tokens = host.Services.GetRequiredService<IOpenIddictTokenManager>();
            var previousId = await FindActiveRefreshTokenIdAsync(tokens, sessions, issued.SessionId, cancellationToken);

            var decorator = new FailingSessionService(sessions, failRotate: true);
            await using var failingHost = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                configureServices: services =>
                {
                    services.RemoveAll<ISessionService>();
                    services.AddSingleton<ISessionService>(decorator);
                });

            // The isolated host has its own token store, so inject failure before issuing in that host.
            var failedIssued = await IssueTokensAsync(failingHost, cancellationToken);
            var failedSessions = failingHost.Services.GetRequiredService<ISessionService>();
            var failedTokens = failingHost.Services.GetRequiredService<IOpenIddictTokenManager>();
            var failedPreviousId = await FindActiveRefreshTokenIdAsync(failedTokens, failedSessions, failedIssued.SessionId, cancellationToken);
            using var response = await RenewAsync(failingHost, failedIssued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(response, cancellationToken);
            Assert.True(failedSessions.IsRefreshTokenActive(failedIssued.SessionId, failedPreviousId));
            Assert.Single(await GetValidRefreshTokenIdsAsync(failedTokens, cancellationToken), failedPreviousId);
            Assert.True(sessions.IsRefreshTokenActive(issued.SessionId, previousId));
        }

        [Fact]
        public async Task RevocationEndpointRevokesRefreshTokenAndIsIdempotent()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);
            var sessions = host.Services.GetRequiredService<ISessionService>();
            var tokens = host.Services.GetRequiredService<IOpenIddictTokenManager>();
            var tokenId = await FindActiveRefreshTokenIdAsync(tokens, sessions, issued.SessionId, cancellationToken);

            using var revoked = await RevokeAsync(host, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                revoked,
                "/connect/revoke",
                "post",
                HttpStatusCode.OK,
                cancellationToken);
            await AssertEmptyResponseAsync(revoked, cancellationToken);
            Assert.True(sessions.IsRefreshTokenActive(issued.SessionId, tokenId));

            using var renewal = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(renewal, cancellationToken);

            using var repeated = await RevokeAsync(host, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                repeated,
                "/connect/revoke",
                "post",
                HttpStatusCode.OK,
                cancellationToken);
            await AssertEmptyResponseAsync(repeated, cancellationToken);
            using var unknown = await RevokeAsync(host, "unknown-refresh-token", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
            await AssertEmptyResponseAsync(unknown, cancellationToken);

            using var invalid = await host.Client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = MockClients.ClientId,
            }), cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            await ContractResponseAssertions.MatchesAsync(
                invalid,
                "/connect/revoke",
                "post",
                HttpStatusCode.BadRequest,
                cancellationToken,
                validateHeaders: true);
            using var error = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(OpenIddictConstants.Errors.InvalidRequest, error.RootElement.GetProperty("error").GetString());
        }

        [Fact]
        public async Task RevokingOneSessionRefreshTokenDoesNotAffectAnotherSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            using var firstClient = host.CreateClient();
            using var secondClient = host.CreateClient();
            var first = await IssueTokensAsync(host, firstClient, cancellationToken);
            var second = await IssueTokensAsync(host, secondClient, cancellationToken);
            Assert.NotEqual(first.SessionId, second.SessionId);

            using var revoked = await RevokeAsync(host, first.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
            await AssertEmptyResponseAsync(revoked, cancellationToken);

            using var firstRenewal = await RenewAsync(host, first.RefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(firstRenewal, cancellationToken);
            using var secondRenewal = await RenewAsync(host, second.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, secondRenewal.StatusCode);
        }

        [Fact]
        public async Task DifferentOAuthClientCannotRevokeAnotherClientsRefreshToken()
        {
            const string confidentialClientId = "cli_revocation_test";
            var clientSecret = Guid.NewGuid().ToString("N");
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            await RegisterConfidentialClientAsync(host.Services, confidentialClientId, clientSecret, cancellationToken);
            var issued = await IssueTokensAsync(host, cancellationToken);

            using var foreignRevocation = await RevokeAsync(
                host,
                issued.RefreshToken,
                confidentialClientId,
                clientSecret,
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, foreignRevocation.StatusCode);
            await AssertEmptyResponseAsync(foreignRevocation, cancellationToken);

            using var renewal = await RenewAsync(host, issued.RefreshToken, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
            using var renewed = JsonDocument.Parse(await renewal.Content.ReadAsStringAsync(cancellationToken));
            var nextRefreshToken = renewed.RootElement.GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(nextRefreshToken));

            using var ownerRevocation = await RevokeAsync(host, nextRefreshToken, MockClients.ClientId, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ownerRevocation.StatusCode);
            await AssertEmptyResponseAsync(ownerRevocation, cancellationToken);
            using var rejectedRenewal = await RenewAsync(host, nextRefreshToken, cancellationToken);
            await AssertInvalidGrantAsync(rejectedRenewal, cancellationToken);
        }

        private static Task<HttpResponseMessage> RenewAsync(
            TokenValidationTests.OidcHost host,
            string refreshToken,
            CancellationToken cancellationToken)
        {
            return host.Client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = MockClients.ClientId,
                    ["refresh_token"] = refreshToken,
                }),
                cancellationToken);
        }

        private static Task<HttpResponseMessage> RevokeAsync(
            TokenValidationTests.OidcHost host,
            string token,
            CancellationToken cancellationToken)
        {
            return RevokeAsync(host, token, MockClients.ClientId, null, cancellationToken);
        }

        private static Task<HttpResponseMessage> RevokeAsync(
            TokenValidationTests.OidcHost host,
            string token,
            string clientId,
            string? clientSecret,
            CancellationToken cancellationToken)
        {
            var values = new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["token"] = token,
                ["token_type_hint"] = OpenIddictConstants.TokenTypeHints.RefreshToken,
            };
            if (!string.IsNullOrWhiteSpace(clientSecret))
            {
                values["client_secret"] = clientSecret;
            }

            return host.Client.PostAsync(
                "/connect/revoke",
                new FormUrlEncodedContent(values),
                cancellationToken);
        }

        private static async Task RegisterConfidentialClientAsync(
            IServiceProvider services,
            string clientId,
            string clientSecret,
            CancellationToken cancellationToken)
        {
            using var scope = services.CreateScope();
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = clientId,
                ClientSecret = clientSecret,
                ClientType = OpenIddictConstants.ClientTypes.Confidential,
                ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
                DisplayName = "Cliente confidencial de revocación",
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Revocation,
                },
            }, cancellationToken);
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
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(OpenIddictConstants.Errors.InvalidGrant, body.RootElement.GetProperty("error").GetString());
            Assert.False(body.RootElement.TryGetProperty("access_token", out _));
            Assert.False(body.RootElement.TryGetProperty("refresh_token", out _));
        }

        private static async Task AssertEmptyResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        }

        private static Task<IssuedTokens> IssueTokensAsync(TokenValidationTests.OidcHost host, CancellationToken cancellationToken)
        {
            return IssueTokensAsync(host, host.Client, cancellationToken);
        }

        private static async Task<IssuedTokens> IssueTokensAsync(
            TokenValidationTests.OidcHost host,
            HttpClient client,
            CancellationToken cancellationToken)
        {
            using var response = await IssueTokenResponseAsync(host, client, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var accessToken = body.RootElement.GetProperty("access_token").GetString();
            var idToken = body.RootElement.GetProperty("id_token").GetString();
            var refreshToken = body.RootElement.GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(accessToken));
            Assert.False(string.IsNullOrWhiteSpace(idToken));
            Assert.False(string.IsNullOrWhiteSpace(refreshToken));
            var sessionId = ReadJwtPayload(accessToken).GetProperty("sid").GetString();
            Assert.False(string.IsNullOrWhiteSpace(sessionId));
            return new IssuedTokens(accessToken, idToken, refreshToken, sessionId);
        }

        private static Task<HttpResponseMessage> IssueTokenResponseAsync(TokenValidationTests.OidcHost host, CancellationToken cancellationToken)
        {
            return IssueTokenResponseAsync(host, host.Client, cancellationToken);
        }

        private static async Task<HttpResponseMessage> IssueTokenResponseAsync(
            TokenValidationTests.OidcHost host,
            HttpClient client,
            CancellationToken cancellationToken,
            Func<Task>? beforeCodeExchange = null,
            string scope = "openid profile email identity.api offline_access")
        {
            const string verifier = "verificador-pkce-seguro-para-refresh-123456789";
            var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={MockClients.ClientId}&redirect_uri={Uri.EscapeDataString(MockClients.RedirectUri)}&response_type=code&scope={Uri.EscapeDataString(scope)}&code_challenge={challenge}&code_challenge_method=S256",
                cancellationToken);
            using var selectorRedirect = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            var selector = new Uri(client.BaseAddress!, selectorRedirect.Headers.Location!);
            var selectorQuery = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            var page = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(
                page.Contains("data-antiforgery=\"", StringComparison.Ordinal),
                $"El selector no incluyó data-antiforgery. Status: {(int)selectorPage.StatusCode} {selectorPage.StatusCode}; " +
                $"Location: {selectorPage.Headers.Location}; Content: {page}");
            var antiforgery = ExtractAttribute(page, "data-antiforgery");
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
            using var authorization = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            var code = QueryHelpers.ParseQuery(authorization.Headers.Location!.Query)["code"].ToString();
            if (beforeCodeExchange is not null)
            {
                Assert.False(string.IsNullOrWhiteSpace(code));
                await beforeCodeExchange();
            }

            return await client.PostAsync(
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
        }

        private static JsonElement ReadJwtPayload(string token)
        {
            var parts = token.Split('.');
            Assert.Equal(3, parts.Length);
            return JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1])).RootElement.Clone();
        }

        private static string[] ReadPermissions(JsonElement payload)
        {
            if (!payload.TryGetProperty("permissions", out var value))
            {
                return [];
            }

            return value.ValueKind == JsonValueKind.Array
                ? value.EnumerateArray().Select(item => item.GetString()!).ToArray()
                : [value.GetString()!];
        }

        private static async Task<string> FindActiveRefreshTokenIdAsync(
            IOpenIddictTokenManager tokens,
            ISessionService sessions,
            string sessionId,
            CancellationToken cancellationToken)
        {
            await foreach (var entry in tokens.ListAsync(null, null, cancellationToken))
            {
                if (!await tokens.HasTypeAsync(entry, OpenIddictConstants.TokenTypeIdentifiers.RefreshToken, cancellationToken))
                {
                    continue;
                }

                var tokenId = await tokens.GetIdAsync(entry, cancellationToken);
                if (!string.IsNullOrWhiteSpace(tokenId) && sessions.IsRefreshTokenActive(sessionId, tokenId))
                {
                    return tokenId;
                }
            }

            throw new Xunit.Sdk.XunitException("No se encontró el refresh token activo vinculado a la sesión.");
        }

        private static async Task<IReadOnlyList<string>> GetValidRefreshTokenIdsAsync(
            IOpenIddictTokenManager tokens,
            CancellationToken cancellationToken)
        {
            var identifiers = new List<string>();
            await foreach (var entry in tokens.ListAsync(null, null, cancellationToken))
            {
                if (await tokens.HasTypeAsync(entry, OpenIddictConstants.TokenTypeIdentifiers.RefreshToken, cancellationToken)
                    && await tokens.HasStatusAsync(entry, OpenIddictConstants.Statuses.Valid, cancellationToken))
                {
                    var identifier = await tokens.GetIdAsync(entry, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(identifier))
                    {
                        identifiers.Add(identifier);
                    }
                }
            }

            return identifiers;
        }

        private static void ReplaceSessionService(IServiceCollection services, bool failLink = false, bool failRotate = false)
        {
            var descriptor = Assert.Single(services, service => service.ServiceType == typeof(ISessionService));
            services.Remove(descriptor);
            services.AddSingleton<ISessionService>(provider => new FailingSessionService(
                (ISessionService)CreateService(provider, descriptor),
                failLink,
                failRotate));
        }

        private static object CreateService(IServiceProvider provider, ServiceDescriptor descriptor)
        {
            if (descriptor.ImplementationInstance is not null)
            {
                return descriptor.ImplementationInstance;
            }

            if (descriptor.ImplementationFactory is not null)
            {
                return descriptor.ImplementationFactory(provider);
            }

            return ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!);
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

        private sealed record IssuedTokens(string AccessToken, string IdToken, string RefreshToken, string SessionId);

        private sealed class MutableTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            internal MutableTimeProvider(DateTimeOffset now) => _now = now;

            public override DateTimeOffset GetUtcNow() => _now;

            internal void Advance(TimeSpan duration) => _now = _now.Add(duration);
        }

        private sealed class FailingSessionService : ISessionService
        {
            private readonly ISessionService _inner;
            private readonly bool _failLink;
            private readonly bool _failRotate;

            internal FailingSessionService(ISessionService inner, bool failLink = false, bool failRotate = false)
            {
                _inner = inner;
                _failLink = failLink;
                _failRotate = failRotate;
            }

            public G1.Identity.Mock.Models.SessionSnapshot Create(
                string sessionId,
                string userId,
                string clientId,
                IReadOnlyList<string> authenticationMethods,
                string deviceLabel,
                string? browserId = null) => _inner.Create(sessionId, userId, clientId, authenticationMethods, deviceLabel, browserId);
            public IReadOnlyList<G1.Identity.Mock.Models.SessionSnapshot> ListActive(string userId) => _inner.ListActive(userId);
            public IReadOnlyList<G1.Identity.Mock.Models.SessionSnapshot> ListActiveForBrowser(string userId, string browserId) => _inner.ListActiveForBrowser(userId, browserId);
            public bool IsSessionOwnedByBrowser(string userId, string browserId, string sessionId) => _inner.IsSessionOwnedByBrowser(userId, browserId, sessionId);
            public G1.Identity.Mock.Models.SessionMutationResult RevokeForBrowser(string userId, string browserId, string sessionId, string reason) => _inner.RevokeForBrowser(userId, browserId, sessionId, reason);
            public bool Touch(string sessionId) => _inner.Touch(sessionId);
            public G1.Identity.Mock.Models.SessionMutationResult Revoke(string userId, string sessionId, string reason) => _inner.Revoke(userId, sessionId, reason);
            public int RevokeAll(string userId, string currentSessionId, bool keepCurrentSession, string reason) => _inner.RevokeAll(userId, currentSessionId, keepCurrentSession, reason);
            public bool LinkRefreshToken(string sessionId, string tokenId) => !_failLink && _inner.LinkRefreshToken(sessionId, tokenId);
            public bool RotateRefreshToken(string sessionId, string previousTokenId, string nextTokenId) => !_failRotate && _inner.RotateRefreshToken(sessionId, previousTokenId, nextTokenId);
            public bool IsRefreshTokenActive(string sessionId, string tokenId) => _inner.IsRefreshTokenActive(sessionId, tokenId);
        }
    }
}
