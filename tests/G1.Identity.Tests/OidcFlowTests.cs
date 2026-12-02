using System.Net;
using G1.Identity.Client;

namespace G1.Identity.Tests;

public sealed class OidcFlowTests(MockFactory factory) : IClassFixture<MockFactory>
{
    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Discovery_PublishesOnlyCodeFlowWithS256AndNoIntrospection()
    {
        using var client = factory.CreateApiClient();
        var discovery = await (await client.GetAsync("/.well-known/openid-configuration", cancellationToken)).ReadJsonAsync();

        Assert.Equal("https://localhost:7180", discovery.GetProperty("issuer").GetString());
        Assert.Equal(["S256"], discovery.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["authorization_code", "refresh_token"], discovery.GetProperty("grant_types_supported").EnumerateArray().Select(value => value.GetString()));
        Assert.False(discovery.TryGetProperty("introspection_endpoint", out _));
    }

    [Fact]
    public async Task CodeFlow_IssuesSignedTokensWithContractClaims()
    {
        var tokens = await factory.LoginAsync("coach.ana");

        using var client = factory.CreateApiClient();
        var jwks = await (await client.GetAsync("/.well-known/jwks.json", cancellationToken)).ReadJsonAsync();
        var kid = jwks.GetProperty("keys")[0].GetProperty("kid").GetString();

        var header = MockStoreTestHelpers.DecodePayload("x." + tokens.AccessToken.Split('.')[0] + ".x");
        Assert.Equal(kid, header.GetProperty("kid").GetString());

        var access = MockStoreTestHelpers.DecodePayload(tokens.AccessToken);
        Assert.Equal("usr_01HXCOACHANA", access.GetProperty("sub").GetString());
        Assert.StartsWith("ses_", access.GetProperty("sid").GetString());
        Assert.Contains(G1Audiences.IdentityApi, access.GetProperty("aud").EnumerateArray().Select(value => value.GetString()));
        Assert.Contains(G1Audiences.G2Api, access.GetProperty("aud").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["coach"], access.GetProperty("roles").EnumerateArray().Select(value => value.GetString()));
        Assert.Empty(access.GetProperty("permissions").EnumerateArray());
        Assert.False(access.TryGetProperty("email", out _));

        var id = MockStoreTestHelpers.DecodePayload(tokens.IdToken!);
        Assert.Equal(MockFactory.ClientId, id.GetProperty("aud").GetString());
        Assert.Equal("nonce-12345678", id.GetProperty("nonce").GetString());
        Assert.Equal(access.GetProperty("sid").GetString(), id.GetProperty("sid").GetString());
        Assert.NotNull(tokens.RefreshToken);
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
    public async Task Authorize_RejectsPlainPkceMissingNonceAndUnregisteredRedirect()
    {
        var plain = await factory.AuthorizeAsync("coach.ana", method: "plain");
        Assert.Equal("invalid_request", plain.Error);

        var noNonce = await factory.AuthorizeAsync("coach.ana", includeNonce: false);
        Assert.Equal("invalid_request", noNonce.Error);

        var badRedirect = await factory.AuthorizeAsync("coach.ana", redirectUri: "http://localhost:5173/callback?x=1");
        Assert.Equal(HttpStatusCode.BadRequest, badRedirect.Status);
        Assert.Null(badRedirect.Location);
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
    public async Task RefreshToken_RotatesAndReuseRevokesTheFamily()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient();

        var first = await client.PostAsync("/connect/token", RefreshForm(tokens.RefreshToken!), cancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var rotated = (await first.ReadJsonAsync()).GetProperty("refresh_token").GetString()!;
        Assert.NotEqual(tokens.RefreshToken, rotated);

        var reuse = await client.PostAsync("/connect/token", RefreshForm(tokens.RefreshToken!), cancellationToken);
        Assert.Equal("invalid_grant", (await reuse.ReadJsonAsync()).GetProperty("error").GetString());

        var afterReuse = await client.PostAsync("/connect/token", RefreshForm(rotated), cancellationToken);
        Assert.Equal("invalid_grant", (await afterReuse.ReadJsonAsync()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task UserInfo_ReturnsOnlyOwnClaims()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient(tokens.AccessToken);

        var response = await client.GetAsync("/connect/userinfo", cancellationToken);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("usr_01HXMEMBERACTIVE", body.GetProperty("sub").GetString());
        Assert.Equal("luis.socio@example.test", body.GetProperty("email").GetString());
        Assert.False(body.TryGetProperty("phone", out _));
    }

    [Fact]
    public async Task Revoke_RefreshToken_IsIdempotentAndPreventsRefresh()
    {
        var tokens = await factory.LoginAsync("member.active");
        using var client = factory.CreateApiClient();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var revoke = await client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = tokens.RefreshToken!,
                ["client_id"] = MockFactory.ClientId,
            }), cancellationToken);
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        }

        var refresh = await client.PostAsync("/connect/token", RefreshForm(tokens.RefreshToken!), cancellationToken);
        Assert.Equal("invalid_grant", (await refresh.ReadJsonAsync()).GetProperty("error").GetString());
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
        await (await api.GetAsync("/api/v1/identity/me", cancellationToken)).AssertProblemAsync(HttpStatusCode.Unauthorized, G1ErrorCodes.SessionInvalid);

        var notRegistered = await client.GetAsync(
            $"/connect/logout?id_token_hint={tokens.IdToken}&post_logout_redirect_uri={Uri.EscapeDataString("http://evil.test/")}",
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, notRegistered.StatusCode);
    }

    private static FormUrlEncodedContent TokenForm(string code, string verifier) => new(new Dictionary<string, string>
    {
        ["grant_type"] = "authorization_code",
        ["client_id"] = MockFactory.ClientId,
        ["code"] = code,
        ["redirect_uri"] = MockFactory.RedirectUri,
        ["code_verifier"] = verifier,
    });

    private static FormUrlEncodedContent RefreshForm(string refreshToken) => new(new Dictionary<string, string>
    {
        ["grant_type"] = "refresh_token",
        ["client_id"] = MockFactory.ClientId,
        ["refresh_token"] = refreshToken,
    });
}
