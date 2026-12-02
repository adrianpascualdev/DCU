using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace G1.Identity.Tests;

/// <summary>Mock de identidad en memoria con entorno Testing.</summary>
public sealed class MockFactory : WebApplicationFactory<Program>
{
    public const string ClientId = "cli_mock_spa";
    public const string RedirectUri = "http://localhost:5173/callback";
    public const string PostLogoutRedirectUri = "http://localhost:5173/";
    public const string AllScopes = "openid profile email offline_access identity.api";

    public string Environment { get; init; } = "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment(Environment);

    public HttpClient CreateApiClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

    public HttpClient CreateApiClient(string accessToken)
    {
        var client = CreateApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>Recorre Authorization Code + PKCE S256 con <c>mock_persona</c> y canjea el código.</summary>
    public async Task<TokenSet> LoginAsync(string persona, string scope = AllScopes)
    {
        var authorization = await AuthorizeAsync(persona, scope);
        Assert.NotNull(authorization.Code);

        using var client = CreateApiClient();
        using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = ClientId,
            ["code"] = authorization.Code!,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = authorization.Verifier,
        }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return new TokenSet(
            body.GetProperty("access_token").GetString()!,
            body.TryGetProperty("id_token", out var idToken) ? idToken.GetString() : null,
            body.TryGetProperty("refresh_token", out var refreshToken) ? refreshToken.GetString() : null,
            authorization.SessionCookie);
    }

    public async Task<AuthorizationResult> AuthorizeAsync(
        string? persona,
        string scope = AllScopes,
        string method = "S256",
        string redirectUri = RedirectUri,
        bool includeNonce = true,
        string? cookie = null)
    {
        var verifier = MockStoreTestHelpers.Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = MockStoreTestHelpers.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var parameters = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = ClientId,
            ["redirect_uri"] = redirectUri,
            ["scope"] = scope,
            ["state"] = "state-12345678",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = method,
        };

        if (includeNonce)
        {
            parameters["nonce"] = "nonce-12345678";
        }

        if (persona is not null)
        {
            parameters["mock_persona"] = persona;
        }

        using var client = CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString("/connect/authorize", parameters));
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var location = response.Headers.Location;
        var query = location is not null && location.IsAbsoluteUri ? QueryHelpers.ParseQuery(location.Query) : [];

        var sessionCookie = response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Select(value => value.Split(';')[0]).FirstOrDefault(value => value.StartsWith("__Host-g1.session=", StringComparison.Ordinal))
            : null;

        return new AuthorizationResult(
            response.StatusCode,
            location,
            query.TryGetValue("code", out var code) ? code.ToString() : null,
            query.TryGetValue("error", out var error) ? error.ToString() : null,
            verifier,
            sessionCookie);
    }
}

public sealed record TokenSet(string AccessToken, string? IdToken, string? RefreshToken, string? SessionCookie);

public sealed record AuthorizationResult(HttpStatusCode Status, Uri? Location, string? Code, string? Error, string Verifier, string? SessionCookie);

internal static class MockStoreTestHelpers
{
    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static JsonElement DecodePayload(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload)).RootElement.Clone();
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    public static async Task AssertProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.ReadJsonAsync();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
        Assert.StartsWith("https://identity.example.test/errors/", problem.GetProperty("type").GetString());
    }
}
