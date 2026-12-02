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
    public const string ClientId = "g3-web";
    public const string RedirectUri = "https://localhost:5173/auth/callback";
    public const string PostLogoutRedirectUri = "https://localhost:5173/auth/logout-callback";
    public const string AllScopes = "openid profile email identity.api";
    public const string G3ServiceSecret = "secreto-de-prueba-g3-service";
    public const string G4ServiceSecret = "secreto-de-prueba-g4-service";

    public string Environment { get; init; } = "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environment);
        builder.UseSetting("G1Mock:ClientSecrets:g3-service", G3ServiceSecret);
        builder.UseSetting("G1Mock:ClientSecrets:g4-service", G4ServiceSecret);
    }

    /// <summary>Pide un token de servicio con Client Credentials (<c>client_secret_basic</c>).</summary>
    public async Task<HttpResponseMessage> RequestServiceTokenAsync(string clientId, string secret, string scope)
    {
        using var client = CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["scope"] = scope }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret}")));
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public async Task<string> GetServiceTokenAsync(string clientId, string scope)
    {
        var secret = clientId == "g3-service" ? G3ServiceSecret : G4ServiceSecret;
        using var response = await RequestServiceTokenAsync(clientId, secret, scope);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadJsonAsync()).GetProperty("access_token").GetString()!;
    }

    public HttpClient CreateApiClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

    public HttpClient CreateApiClient(string accessToken)
    {
        var client = CreateApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>Recorre Authorization Code + PKCE S256 con <c>mock_persona</c> y canjea el código.</summary>
    public async Task<TokenSet> LoginAsync(string persona, string scope = AllScopes, string clientId = ClientId)
    {
        var authorization = await AuthorizeAsync(persona, scope, clientId: clientId);
        Assert.NotNull(authorization.Code);

        using var client = CreateApiClient();
        using var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["code"] = authorization.Code!,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = authorization.Verifier,
        }), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return new TokenSet(
            body.GetProperty("access_token").GetString()!,
            body.TryGetProperty("id_token", out var idToken) ? idToken.GetString() : null,
            body.TryGetProperty("refresh_token", out _),
            authorization.SessionCookie);
    }

    public async Task<AuthorizationResult> AuthorizeAsync(
        string? persona,
        string scope = AllScopes,
        string method = "S256",
        string redirectUri = RedirectUri,
        bool includeNonce = true,
        string? cookie = null,
        string clientId = ClientId)
    {
        var verifier = MockStoreTestHelpers.Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = MockStoreTestHelpers.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var parameters = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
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

public sealed record TokenSet(string AccessToken, string? IdToken, bool HasRefreshToken, string? SessionCookie);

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
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("detail").GetString()));
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("instance").GetString()));
        Assert.StartsWith("https://identity.example.test/errors/", problem.GetProperty("type").GetString());
    }
}
