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
        Assert.Equal([G1Permissions.UsersLookup, G1Permissions.UsersSummaryRead], me.Permissions);
        Assert.StartsWith("ses_", me.SessionId);

        var raw = await (await client.GetAsync("/api/v1/identity/me", cancellationToken)).ReadJsonAsync();
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", raw.GetProperty("authenticatedAt").GetString());
    }

    [Fact]
    public async Task Me_WithoutToken_Returns401Unauthenticated()
    {
        using var client = factory.CreateApiClient();
        var response = await client.GetAsync("/api/v1/identity/me", cancellationToken);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
    }

    [Theory]
    [InlineData("token.expired")]
    [InlineData("token.revoked")]
    [InlineData("token.wrong-audience")]
    [InlineData("token.invalid-signature")]
    public async Task Me_WithInvalidToken_Returns401Unauthenticated(string persona)
    {
        var tokens = await factory.LoginAsync(persona);
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/api/v1/identity/me", cancellationToken);

        await response.AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Me_WithServiceToken_Returns403()
    {
        using var client = factory.CreateApiClient(await factory.GetServiceTokenAsync("g3-service", "identity.api"));

        await (await client.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);
    }

    [Theory]
    [InlineData("usr_01HXMEMBERACTIVE", "active")]
    [InlineData("usr_01HXINACTIVE", "inactive")]
    [InlineData("usr_01HXLOCKED", "inactive")]
    public async Task Verification_ReturnsOnlyUserIdAndStatus(string userId, string status)
    {
        using var client = factory.CreateApiClient(await factory.GetServiceTokenAsync("g3-service", "identity.api"));

        var body = await (await client.GetAsync($"/api/v1/identity/users/{userId}/verification", cancellationToken)).ReadJsonAsync();

        Assert.Equal(["userId", "status"], body.EnumerateObject().Select(property => property.Name));
        Assert.Equal(userId, body.GetProperty("userId").GetString());
        Assert.Equal(status, body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Verification_ReturnsDocumentedErrors()
    {
        using var g3 = factory.CreateApiClient(await factory.GetServiceTokenAsync("g3-service", "identity.api"));
        await (await g3.GetAsync("/api/v1/identity/users/usr_01HXDESCONOCIDO/verification", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.NotFound, G1ErrorCodes.UserNotFound);
        await (await g3.GetAsync("/api/v1/identity/users/no-valido/verification", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.InvalidRequest);

        using var anonymous = factory.CreateApiClient();
        await (await anonymous.GetAsync("/api/v1/identity/users/usr_01HXMEMBERACTIVE/verification", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);

        // g4-service no tiene identity.users.verify.
        using var g4 = factory.CreateApiClient(await factory.GetServiceTokenAsync("g4-service", "identity.api"));
        await (await g4.GetAsync("/api/v1/identity/users/usr_01HXMEMBERACTIVE/verification", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);

        // Un usuario tampoco.
        var user = await factory.LoginAsync("admin.club");
        using var userClient = factory.CreateApiClient(user.AccessToken);
        await (await userClient.GetAsync("/api/v1/identity/users/usr_01HXMEMBERACTIVE/verification", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);

        // Token de servicio para otra audiencia.
        using var wrongAudience = factory.CreateApiClient(await factory.GetServiceTokenAsync("g4-service", "socios.api"));
        await (await wrongAudience.GetAsync("/api/v1/identity/users/usr_01HXMEMBERACTIVE/verification", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task Delegation_UsesTheActorFromTheTokenAndListsModules()
    {
        var tutor = await factory.LoginAsync("tutor.familiar");
        using var client = factory.CreateApiClient(tutor.AccessToken);

        var full = await client.GetFromJsonAsync<Delegation>("/api/v1/identity/me/delegations/usr_01HXPLAYERMINOR", cancellationToken);
        Assert.Equal("usr_01HXPLAYERMINOR", full!.SubjectUserId);
        Assert.Equal("active", full.Status);
        Assert.Equal([DelegationModules.Deportiva, DelegationModules.Socios], full.Modules);

        var sportOnly = await client.GetFromJsonAsync<Delegation>("/api/v1/identity/me/delegations/usr_01HXPLAYERMINORSPORT", cancellationToken);
        Assert.Equal([DelegationModules.Deportiva], sportOnly!.Modules);

        await (await client.GetAsync("/api/v1/identity/me/delegations/usr_01HXMEMBERACTIVE", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.NotFound, G1ErrorCodes.DelegationNotFound);

        // El rol tutor no basta: sin delegación, 404.
        var other = await factory.LoginAsync("tutor.no-delegation");
        using var otherClient = factory.CreateApiClient(other.AccessToken);
        await (await otherClient.GetAsync("/api/v1/identity/me/delegations/usr_01HXPLAYERMINOR", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.NotFound, G1ErrorCodes.DelegationNotFound);
    }

    [Fact]
    public async Task ContactsLookup_ReturnsOnlyVerifiedAndConsentedChannels()
    {
        using var client = factory.CreateApiClient(await factory.GetServiceTokenAsync("g4-service", "identity.api"));

        var response = await client.PostAsJsonAsync("/api/v1/identity/contacts/lookup", new ContactsLookupRequest(
            ContactPurposes.ClubNotification,
            ["usr_01HXMEMBERACTIVE", "usr_01HXMEMBERPHONE", "usr_01HXMEMBERNOCONSENT", "usr_01HXINACTIVE", "usr_01HXDESCONOCIDO", "usr_01HXMEMBERACTIVE"]),
            cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<ContactsLookupResponse>(cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["usr_01HXMEMBERACTIVE", "usr_01HXMEMBERPHONE"], result!.Items.Select(item => item.UserId));

        var active = result.Items[0];
        Assert.Equal(["email", "phone"], active.Channels.Select(channel => channel.Type));
        Assert.All(result.Items.SelectMany(item => item.Channels), channel => Assert.True(channel.Verified));

        var phoneUnverified = result.Items[1];
        Assert.Equal(["email"], phoneUnverified.Channels.Select(channel => channel.Type));

        var raw = await (await client.PostAsJsonAsync("/api/v1/identity/contacts/lookup",
            new ContactsLookupRequest(ContactPurposes.ClubNotification, ["usr_01HXMEMBERACTIVE"]), cancellationToken)).ReadJsonAsync();
        Assert.Equal("2026-09-01T00:00:00Z", raw.GetProperty("items")[0].GetProperty("channels")[0].GetProperty("consentedAt").GetString());
    }

    [Fact]
    public async Task ContactsLookup_ValidatesPurposeBatchAndPermission()
    {
        using var g4 = factory.CreateApiClient(await factory.GetServiceTokenAsync("g4-service", "identity.api"));

        await (await g4.PostAsJsonAsync("/api/v1/identity/contacts/lookup",
            new ContactsLookupRequest("marketing", ["usr_01HXMEMBERACTIVE"]), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.InvalidRequest);

        await (await g4.PostAsJsonAsync("/api/v1/identity/contacts/lookup",
            new ContactsLookupRequest(ContactPurposes.ClubNotification, []), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.InvalidRequest);

        var tooMany = Enumerable.Range(0, 101).Select(index => $"usr_{index}").ToList();
        await (await g4.PostAsJsonAsync("/api/v1/identity/contacts/lookup",
            new ContactsLookupRequest(ContactPurposes.ClubNotification, tooMany), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.InvalidRequest);

        using var malformed = new StringContent("{ no es json", System.Text.Encoding.UTF8, "application/json");
        await (await g4.PostAsync("/api/v1/identity/contacts/lookup", malformed, cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.InvalidRequest);

        using var g3 = factory.CreateApiClient(await factory.GetServiceTokenAsync("g3-service", "identity.api"));
        await (await g3.PostAsJsonAsync("/api/v1/identity/contacts/lookup",
            new ContactsLookupRequest(ContactPurposes.ClubNotification, ["usr_01HXMEMBERACTIVE"]), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Summary_EnforcesExplicitPermissionAndMinimisesData()
    {
        var coach = await factory.LoginAsync("coach.ana");
        using var coachClient = factory.CreateApiClient(coach.AccessToken);
        await (await coachClient.GetAsync("/api/v1/identity/users/usr_01HXPLAYERMINOR/summary", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.Forbidden, G1ErrorCodes.Forbidden);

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
        var admin = await factory.LoginAsync("admin.club");
        using var client = factory.CreateApiClient(admin.AccessToken);

        var response = await client.PostAsJsonAsync("/api/v1/identity/users/lookup",
            new LookupRequest(["usr_01HXCOACHANA", "usr_01HXCOACHANA", "usr_01HXDESCONOCIDO"]), cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<LookupResponse>(cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["usr_01HXCOACHANA"], result!.Users.Select(user => user.UserId));
        Assert.Equal(["usr_01HXDESCONOCIDO"], result.Missing);

        var tooMany = Enumerable.Range(0, 101).Select(index => $"usr_{index}").ToList();
        await (await client.PostAsJsonAsync("/api/v1/identity/users/lookup", new LookupRequest(tooMany), cancellationToken))
            .AssertProblemAsync(HttpStatusCode.BadRequest, G1ErrorCodes.InvalidRequest);
    }

    [Fact]
    public async Task Sessions_ListRevokeOtherAndForeignReturns404()
    {
        var first = await factory.LoginAsync("comms.staff");
        var second = await factory.LoginAsync("comms.staff");
        var stranger = await factory.LoginAsync("sponsor.acme");

        using var client = factory.CreateApiClient(second.AccessToken);
        var list = await client.GetFromJsonAsync<SessionList>("/api/v1/identity/sessions", cancellationToken);
        var current = Assert.Single(list!.Items, session => session.Current);
        var other = Assert.Single(list.Items, session => !session.Current);

        var strangerSid = MockStoreTestHelpers.DecodePayload(stranger.AccessToken).GetProperty("sid").GetString();
        await (await client.DeleteAsync($"/api/v1/identity/sessions/{strangerSid}", cancellationToken))
            .AssertProblemAsync(HttpStatusCode.NotFound, G1ErrorCodes.NotFound);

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
    public async Task Logout_RevokesSession()
    {
        var tokens = await factory.LoginAsync("supporter.fan");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/identity/logout", content: null, cancellationToken)).StatusCode);
        await (await client.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task SessionCookie_IsNotAcceptedByTheApi()
    {
        var tokens = await factory.LoginAsync("member.phone-unverified");
        Assert.NotNull(tokens.SessionCookie);
        using var client = factory.CreateApiClient();

        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/me");
        me.Headers.Add("Cookie", tokens.SessionCookie);
        await (await client.SendAsync(me, cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task Catalogs_DistinguishCommonAndModuleRolesAndSupportETag()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/api/v1/identity/catalog/roles", cancellationToken);
        var catalog = await response.Content.ReadFromJsonAsync<RoleCatalog>(cancellationToken);
        Assert.False(catalog!.Provisional);
        Assert.Equal(G1Roles.Common.Order(), catalog.Items.Where(role => role.Kind == "common").Select(role => role.Code).Order());
        Assert.Equal(G1Roles.Module.Order(), catalog.Items.Where(role => role.Kind == "module").Select(role => role.Code).Order());

        using var conditional = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/catalog/roles");
        conditional.Headers.IfNoneMatch.Add(response.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(conditional, cancellationToken)).StatusCode);

        var permissions = await client.GetFromJsonAsync<PermissionCatalog>("/api/v1/identity/catalog/permissions", cancellationToken);
        Assert.Equal(G1Permissions.All.Order(), permissions!.Items.Select(permission => permission.Code).Order());
    }
}
