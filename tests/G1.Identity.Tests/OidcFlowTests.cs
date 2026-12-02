using System.Net;
using G1.Identity.Client;

namespace G1.Identity.Tests;

public sealed class OidcFlowTests(MockFactory factory) : IClassFixture<MockFactory>
{
    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Discovery_PublishesCodeFlowWithS256AndClientCredentials()
    {
        using var client = factory.CreateApiClient();
        var discovery = await (await client.GetAsync("/.well-known/openid-configuration", cancellationToken)).ReadJsonAsync();

        Assert.Equal("https://localhost:7180", discovery.GetProperty("issuer").GetString());
        Assert.Equal(["S256"], discovery.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["authorization_code", "client_credentials"], discovery.GetProperty("grant_types_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["none", "client_secret_basic", "client_secret_post"], discovery.GetProperty("token_endpoint_auth_methods_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.DoesNotContain("offline_access", discovery.GetProperty("scopes_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["RS256"], discovery.GetProperty("id_token_signing_alg_values_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.False(discovery.TryGetProperty("introspection_endpoint", out _));
    }

    [Fact]
    public async Task CodeFlow_IssuesSingleAudienceTokenWithoutRefreshToken()
    {
        var tokens = await factory.LoginAsync("coach.ana");

        using var client = factory.CreateApiClient();
        var jwks = await (await client.GetAsync("/.well-known/jwks.json", cancellationToken)).ReadJsonAsync();
        var key = jwks.GetProperty("keys")[0];
        Assert.Equal("RS256", key.GetProperty("alg").GetString());

        var header = MockStoreTestHelpers.DecodePayload("x." + tokens.AccessToken.Split('.')[0] + ".x");
        Assert.Equal(key.GetProperty("kid").GetString(), header.GetProperty("kid").GetString());
        Assert.Equal("RS256", header.GetProperty("alg").GetString());

        var access = MockStoreTestHelpers.DecodePayload(tokens.AccessToken);
        Assert.Equal("usr_01HXCOACHANA", access.GetProperty("sub").GetString());
        Assert.StartsWith("ses_", access.GetProperty("sid").GetString());
        Assert.Equal(G1Audiences.IdentityApi, access.GetProperty("aud").GetString());
        Assert.Equal(MockFactory.ClientId, access.GetProperty("client_id").GetString());
        Assert.Equal(["coach"], access.GetProperty("roles").EnumerateArray().Select(value => value.GetString()));
        Assert.Empty(access.GetProperty("permissions").EnumerateArray());
        Assert.True(access.TryGetProperty("nbf", out _));
        Assert.False(access.TryGetProperty("email", out _));

        var id = MockStoreTestHelpers.DecodePayload(tokens.IdToken!);
        Assert.Equal(MockFactory.ClientId, id.GetProperty("aud").GetString());
        Assert.Equal("nonce-12345678", id.GetProperty("nonce").GetString());
        Assert.Equal(["coach"], id.GetProperty("roles").EnumerateArray().Select(value => value.GetString()));
        Assert.False(tokens.HasRefreshToken);
    }

    [Theory]
    [InlineData("g2-web", "openid profile deportiva.api", "deportiva-api")]
    [InlineData("g3-web", "openid profile socios.api", "socios-api")]
    [InlineData("g4-web", "openid profile g4.api", "g4-api")]
    public async Task ModuleClients_GetTokenForTheirOwnAudience(string clientId, string scope, string audience)
    {
        var tokens = await factory.LoginAsync("member.active", scope, clientId);
        var access = MockStoreTestHelpers.DecodePayload(tokens.AccessToken);

        Assert.Equal(audience, access.GetProperty("aud").GetString());
        Assert.Equal(scope, access.GetProperty("scope").GetString());

        // Un token de otra API no sirve en la API de identidad.
        using var api = factory.CreateApiClient(tokens.AccessToken);
        await (await api.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
    }

    [Theory]
    [InlineData("openid profile offline_access socios.api")]
    [InlineData("openid profile socios.api identity.api")]
    [InlineData("openid profile deportiva.api")]
    [InlineData("profile socios.api")]
    public async Task Authorize_RejectsOfflineAccessSeveralAudiencesForeignScopesAndMissingOpenId(string scope)
    {
        var result = await factory.AuthorizeAsync("member.active", scope);

        Assert.Equal("invalid_scope", result.Error);
        Assert.Null(result.Code);
    }

    [Fact]
    public async Task Authorize_RejectsServiceClients()
    {
        var result = await factory.AuthorizeAsync("member.active", clientId: "g4-service");

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Null(result.Location);
    }

    [Fact]
    public async Task Token_WithWrongVerifierOrReusedCode_ReturnsInvalidGrant()
    {
        var authorization = await factory.AuthorizeAsync("coach.ana");
        using var client = factory.CreateApiClient();

        var wrongVerifier = await client.PostAsync("/connect/token", TokenForm(authorization.Code!, new string('a', 43)), cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, wrongVerifier.StatusCode);
        Assert.Equal("invalid_grant", (await wrongVerifier.ReadJsonAsync()).GetProperty("error").GetString());

        // El código quedó consumido por el intento fallido: tampoco vale con el verificador correcto.
        var reused = await client.PostAsync("/connect/token", TokenForm(authorization.Code!, authorization.Verifier), cancellationToken);
        Assert.Equal("invalid_grant", (await reused.ReadJsonAsync()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Token_RejectsRefreshTokenGrant()
    {
        using var client = factory.CreateApiClient();
        var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = MockFactory.ClientId,
            ["refresh_token"] = "rt_cualquiera",
        }), cancellationToken);

        Assert.Equal("unsupported_grant_type", (await response.ReadJsonAsync()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Authorize_RejectsPlainPkceMissingNonceAndUnregisteredRedirect()
    {
        var plain = await factory.AuthorizeAsync("coach.ana", method: "plain");
        Assert.Equal("invalid_request", plain.Error);

        var noNonce = await factory.AuthorizeAsync("coach.ana", includeNonce: false);
        Assert.Equal("invalid_request", noNonce.Error);

        var http = await factory.AuthorizeAsync("coach.ana", redirectUri: "http://localhost:5173/auth/callback");
        Assert.Equal(HttpStatusCode.BadRequest, http.Status);
        Assert.Null(http.Location);

        var badRedirect = await factory.AuthorizeAsync("coach.ana", redirectUri: MockFactory.RedirectUri + "?x=1");
        Assert.Equal(HttpStatusCode.BadRequest, badRedirect.Status);
    }

    [Fact]
    public async Task Authorize_WithoutSession_RedirectsToPersonaSelector()
    {
        var result = await factory.AuthorizeAsync(persona: null);

        Assert.Equal(HttpStatusCode.Redirect, result.Status);
        Assert.StartsWith("/mock/login?returnUrl=", result.Location!.OriginalString);
    }

    [Theory]
    [InlineData("user.inactive")]
    [InlineData("user.locked")]
    [InlineData("persona.inexistente")]
    public async Task Authorize_WithNonActivePersona_ReturnsGenericAccessDenied(string persona)
    {
        var result = await factory.AuthorizeAsync(persona);

        Assert.Equal("access_denied", result.Error);
        Assert.Null(result.Code);
    }

    [Fact]
    public async Task ClientCredentials_IssuesServiceTokenWithAudiencePermissionsOnly()
    {
        var token = await factory.GetServiceTokenAsync("g4-service", "socios.api");
        var payload = MockStoreTestHelpers.DecodePayload(token);

        Assert.Equal("g4-service", payload.GetProperty("sub").GetString());
        Assert.Equal("socios-api", payload.GetProperty("aud").GetString());
        Assert.False(payload.TryGetProperty("sid", out _));
        Assert.False(payload.TryGetProperty("roles", out _));
        Assert.Equal(
            ["socios.events.read", "socios.quota.status.read", "socios.recipients.resolve"],
            payload.GetProperty("permissions").EnumerateArray().Select(value => value.GetString()));

        var deportiva = MockStoreTestHelpers.DecodePayload(await factory.GetServiceTokenAsync("g4-service", "deportiva.api"));
        Assert.Equal(["deportiva.integration.read", "deportiva.scope.read"], deportiva.GetProperty("permissions").EnumerateArray().Select(value => value.GetString()));

        var g3 = MockStoreTestHelpers.DecodePayload(await factory.GetServiceTokenAsync("g3-service", "identity.api"));
        Assert.Equal(["identity.users.verify"], g3.GetProperty("permissions").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task ClientCredentials_AcceptsClientSecretPost()
    {
        using var client = factory.CreateApiClient();
        var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "g3-service",
            ["client_secret"] = MockFactory.G3ServiceSecret,
            ["scope"] = "identity.api",
        }), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.ReadJsonAsync()).TryGetProperty("refresh_token", out _));
    }

    [Theory]
    [InlineData("g4-service", "secreto-incorrecto-123456", "socios.api", "invalid_client")]
    [InlineData("g3-service", MockFactory.G3ServiceSecret, "socios.api", "invalid_scope")]
    [InlineData("g4-service", MockFactory.G4ServiceSecret, "socios.api deportiva.api", "invalid_scope")]
    [InlineData("g4-service", MockFactory.G4ServiceSecret, "", "invalid_scope")]
    [InlineData("g3-web", "", "socios.api", "unauthorized_client")]
    public async Task ClientCredentials_RejectsBadSecretForeignScopeSeveralAudiencesAndPublicClients(string clientId, string secret, string scope, string error)
    {
        HttpResponseMessage response;
        if (secret.Length == 0)
        {
            using var client = factory.CreateApiClient();
            response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["scope"] = scope,
            }), cancellationToken);
        }
        else
        {
            response = await factory.RequestServiceTokenAsync(clientId, secret, scope);
        }

        Assert.Equal(error, (await response.ReadJsonAsync()).GetProperty("error").GetString());
        response.Dispose();
    }

    [Fact]
    public async Task UserInfo_ReturnsOnlyOwnClaimsForAnyAudience()
    {
        var tokens = await factory.LoginAsync("member.active", "openid profile email socios.api");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/connect/userinfo", cancellationToken);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("usr_01HXMEMBERACTIVE", body.GetProperty("sub").GetString());
        Assert.Equal("luis.socio@example.test", body.GetProperty("email").GetString());
        Assert.Equal(["member"], body.GetProperty("roles").EnumerateArray().Select(value => value.GetString()));
        Assert.False(body.TryGetProperty("phone", out _));

        using var service = factory.CreateApiClient(await factory.GetServiceTokenAsync("g3-service", "identity.api"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await service.GetAsync("/connect/userinfo", cancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Revoke_AccessToken_IsIdempotentAndRejectsLaterUse()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var revoke = await client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = tokens.AccessToken,
                ["client_id"] = MockFactory.ClientId,
            }), cancellationToken);
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        }

        using var api = factory.CreateApiClient(tokens.AccessToken);
        await (await api.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task OidcLogout_WithIdTokenHint_RevokesSessionAndRedirectsExactly()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient();

        var logout = await client.GetAsync(
            $"/connect/logout?id_token_hint={tokens.IdToken}&post_logout_redirect_uri={Uri.EscapeDataString(MockFactory.PostLogoutRedirectUri)}&state=bye-123",
            cancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(MockFactory.PostLogoutRedirectUri + "?state=bye-123", logout.Headers.Location!.ToString());

        using var api = factory.CreateApiClient(tokens.AccessToken);
        await (await api.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.Unauthenticated);

        var notRegistered = await client.GetAsync(
            $"/connect/logout?id_token_hint={tokens.IdToken}&post_logout_redirect_uri={Uri.EscapeDataString("https://evil.test/")}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, notRegistered.StatusCode);
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheExactHttpsOriginWithoutWildcard()
    {
        using var client = factory.CreateApiClient();

        using var allowed = new HttpRequestMessage(HttpMethod.Options, "/api/v1/identity/me");
        allowed.Headers.Add("Origin", "https://localhost:5173");
        allowed.Headers.Add("Access-Control-Request-Method", "GET");
        allowed.Headers.Add("Access-Control-Request-Headers", "authorization");
        var allowedResponse = await client.SendAsync(allowed, cancellationToken);
        Assert.Equal("https://localhost:5173", allowedResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(allowedResponse.Headers.Contains("Access-Control-Allow-Credentials"));

        using var http = new HttpRequestMessage(HttpMethod.Options, "/api/v1/identity/me");
        http.Headers.Add("Origin", "http://localhost:5173");
        http.Headers.Add("Access-Control-Request-Method", "GET");
        Assert.False((await client.SendAsync(http, cancellationToken)).Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static FormUrlEncodedContent TokenForm(string code, string verifier) => new(new Dictionary<string, string>
    {
        ["grant_type"] = "authorization_code",
        ["client_id"] = MockFactory.ClientId,
        ["code"] = code,
        ["redirect_uri"] = MockFactory.RedirectUri,
        ["code_verifier"] = verifier,
    });
}
