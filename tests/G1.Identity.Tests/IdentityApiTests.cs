using System.Net;
using System.Net.Http.Json;
using G1.Identity.Client;
using G1.Identity.Client.Models;

namespace G1.Identity.Tests;

public sealed class IdentityApiTests(MockFactory factory) : IClassFixture<MockFactory>
{
    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Me_ReturnsIdentityWithNoStore()
    {
        var tokens = await factory.LoginAsync("admin.club");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/api/v1/identity/me", cancellationToken);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>(cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.True(response.Headers.Contains("X-Correlation-ID"));
        Assert.Equal("usr_01HXADMINCLUB", me!.UserId);
        Assert.Equal([G1Roles.ClubAdmin], me.Roles);
        Assert.Equal(
            [G1Permissions.Admin, G1Permissions.UsersLookup, G1Permissions.UsersSummaryRead],
            me.Permissions.Order(StringComparer.Ordinal));
        Assert.StartsWith("ses_", me.SessionId);

        var raw = await (await client.GetAsync("/api/v1/identity/me", cancellationToken)).ReadJsonAsync();
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", raw.GetProperty("authenticatedAt").GetString());
    }

    [Fact]
    public async Task Me_WithoutCredential_Returns401SessionRequired()
    {
        using var client = factory.CreateApiClient();
        var response = await client.GetAsync("/api/v1/identity/me", cancellationToken);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionRequired);
    }

    [Theory]
    [InlineData("token.expired")]
    [InlineData("token.revoked")]
    [InlineData("token.wrong-audience")]
    [InlineData("token.invalid-signature")]
    public async Task Me_WithEdgeCaseToken_Returns401SessionInvalid(string persona)
    {
        var tokens = await factory.LoginAsync(persona);
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/api/v1/identity/me", cancellationToken);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionInvalid);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Me_WithUnverifiedEmail_HasNoPermissions()
    {
        var tokens = await factory.LoginAsync("user.unverified");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var me = await client.GetFromJsonAsync<MeResponse>("/api/v1/identity/me", cancellationToken);

        Assert.False(me!.EmailVerified);
        Assert.Empty(me.Permissions);
    }

    [Fact]
    public async Task Summary_EnforcesPermissionAndMinimisesData()
    {
        var coach = await factory.LoginAsync("coach.ana");
        using var coachClient = factory.CreateApiClient(coach.AccessToken);
        await (await coachClient.GetAsync("/api/v1/identity/users/usr_01HXPLAYERMINOR/summary", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.PermissionDenied);

        var admin = await factory.LoginAsync("admin.club");
        using var adminClient = factory.CreateApiClient(admin.AccessToken);
        var minor = await (await adminClient.GetAsync("/api/v1/identity/users/usr_01HXPLAYERMINOR/summary", cancellationToken)).ReadJsonAsync();

        Assert.Equal(["userId", "displayName", "roles", "active"], minor.EnumerateObject().Select(property => property.Name));

        await (await adminClient.GetAsync("/api/v1/identity/users/usr_01HXDESCONOCIDO/summary", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.NotFound, G1ErrorCodes.UserNotFound);
    }

    [Fact]
    public async Task Lookup_DeduplicatesSeparatesMissingAndValidatesBatch()
    {
        var comms = await factory.LoginAsync("comms.staff");
        using var client = factory.CreateApiClient(comms.AccessToken);

        var response = await client.PostAsJsonAsync("/api/v1/identity/users/lookup",
            new LookupRequest(["usr_01HXCOACHANA", "usr_01HXCOACHANA", "usr_01HXDESCONOCIDO"]), cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<LookupResponse>(cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["usr_01HXCOACHANA"], result!.Users.Select(user => user.UserId));
        Assert.Equal(["usr_01HXDESCONOCIDO"], result.Missing);

        var tooMany = Enumerable.Range(0, 101).Select(index => $"usr_{index}").ToList();
        await (await client.PostAsJsonAsync("/api/v1/identity/users/lookup", new LookupRequest(tooMany), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.RequestInvalid);

        await (await client.PostAsJsonAsync("/api/v1/identity/users/lookup", new LookupRequest(["no-valido"]), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.RequestInvalid);

        using var malformed = new StringContent("{ no es json", System.Text.Encoding.UTF8, "application/json");
        await (await client.PostAsync("/api/v1/identity/users/lookup", malformed, cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.RequestInvalid);
    }

    [Fact]
    public async Task Sessions_ListRevokeOtherAndForeignReturns404()
    {
        var first = await factory.LoginAsync("tutor.familiar");
        var second = await factory.LoginAsync("tutor.familiar");
        var stranger = await factory.LoginAsync("sponsor.acme");

        using var client = factory.CreateApiClient(second.AccessToken);
        var list = await client.GetFromJsonAsync<SessionList>("/api/v1/identity/sessions", cancellationToken);
        var current = Assert.Single(list!.Items, session => session.Current);
        var other = Assert.Single(list.Items, session => !session.Current);

        var strangerSid = MockStoreTestHelpers.DecodePayload(stranger.AccessToken).GetProperty("sid").GetString();
        await (await client.DeleteAsync($"/api/v1/identity/sessions/{strangerSid}", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.NotFound, G1ErrorCodes.UserNotFound);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/identity/sessions/{other.SessionId}", cancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/identity/sessions/{other.SessionId}", cancellationToken)).StatusCode);

        using var firstClient = factory.CreateApiClient(first.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await firstClient.GetAsync("/api/v1/identity/me", cancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/identity/me", cancellationToken)).StatusCode);
        Assert.Equal(current.SessionId, MockStoreTestHelpers.DecodePayload(second.AccessToken).GetProperty("sid").GetString());
    }

    [Fact]
    public async Task RevokeAll_KeepsCurrentSessionByDefault()
    {
        var other = await factory.LoginAsync("kit.staff");
        var current = await factory.LoginAsync("kit.staff");
        using var client = factory.CreateApiClient(current.AccessToken);

        var response = await client.PostAsync("/api/v1/identity/sessions/revoke-all", content: null, cancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/identity/me", cancellationToken)).StatusCode);
        using var otherClient = factory.CreateApiClient(other.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherClient.GetAsync("/api/v1/identity/me", cancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesSessionAndRefreshToken()
    {
        var tokens = await factory.LoginAsync("supporter.fan");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/identity/logout", content: null, cancellationToken)).StatusCode);
        await (await client.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionInvalid);

        using var anonymous = factory.CreateApiClient();
        var refresh = await anonymous.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = MockFactory.ClientId,
            ["refresh_token"] = tokens.RefreshToken!,
        }), cancellationToken);
        Assert.Equal("invalid_grant", (await refresh.ReadJsonAsync()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task CookieSession_ReadsMeAndRequiresCsrfHeaderOnWrites()
    {
        var tokens = await factory.LoginAsync("member.phone-unverified");
        Assert.NotNull(tokens.SessionCookie);
        using var client = factory.CreateApiClient();

        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/me");
        me.Headers.Add("Cookie", tokens.SessionCookie);
        var meResponse = await client.SendAsync(me, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        Assert.False((await meResponse.Content.ReadFromJsonAsync<MeResponse>(cancellationToken))!.PhoneVerified);

        using var withoutHeader = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/logout");
        withoutHeader.Headers.Add("Cookie", tokens.SessionCookie);
        await (await client.SendAsync(withoutHeader, cancellationToken)).AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.RequestInvalid);

        using var withHeader = new HttpRequestMessage(HttpMethod.Post, "/api/v1/identity/logout");
        withHeader.Headers.Add("Cookie", tokens.SessionCookie);
        withHeader.Headers.Add("X-G1-CSRF", "1");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(withHeader, cancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Catalogs_AreVersionedAndSupportETag()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/api/v1/identity/catalog/roles", cancellationToken);
        var catalog = await response.Content.ReadFromJsonAsync<RoleCatalog>(cancellationToken);
        Assert.True(catalog!.Provisional);
        Assert.Equal(G1Roles.All.Order(), catalog.Items.Select(role => role.Code).Order());

        using var conditional = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/catalog/roles");
        conditional.Headers.IfNoneMatch.Add(response.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(conditional, cancellationToken)).StatusCode);

        var permissions = await client.GetFromJsonAsync<PermissionCatalog>("/api/v1/identity/catalog/permissions", cancellationToken);
        Assert.Equal(G1Permissions.All.Order(), permissions!.Items.Select(permission => permission.Code).Order());
    }
}
