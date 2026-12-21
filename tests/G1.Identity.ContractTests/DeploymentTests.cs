using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests;

/// <summary>Ajustes de un entorno desplegado: claves persistentes, acceso restringido y límites configurables.</summary>
public sealed class DeploymentTests
{
    private const string Password = "clave-de-pruebas-larga";
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConfiguredKeysKeepTheSameJwksAcrossRestarts()
    {
        var configuration = Keys(NewKey(), NewKey());
        var first = await ReadJwksAsync(configuration);
        var second = await ReadJwksAsync(configuration);

        Assert.Equal(first, second);
        var key = Assert.Single(JsonDocument.Parse(first).RootElement.GetProperty("keys").EnumerateArray());
        Assert.Equal("RS256", key.GetProperty("alg").GetString());
        Assert.False(key.TryGetProperty("d", out _));
    }

    [Theory]
    [InlineData("/identity/select-persona")]
    [InlineData("/api/v1/identity/mock/personas")]
    [InlineData("/API/v1/identity/mock/personas")]
    public async Task TestAccessPasswordProtectsPersonasButNotTheProtocol(string path)
    {
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(
            _cancellation,
            configuration: new Dictionary<string, string?> { ["Identity:Deployment:TestAccessPassword"] = Password });
        using var client = host.CreateClient();

        using var anonymous = await client.GetAsync(path, _cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("Basic", Assert.Single(anonymous.Headers.WwwAuthenticate).Scheme);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(client, path, "clave-equivocada-larga"));
        Assert.NotEqual(HttpStatusCode.Unauthorized, await StatusAsync(client, path, Password));

        using var discovery = await client.GetAsync("/.well-known/openid-configuration", _cancellation);
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
    }

    [Theory]
    [InlineData(null, 10)]
    [InlineData("13", 13)]
    public async Task TokenLimitIsConfigurableAndKeepsItsDefault(string? configured, int expected)
    {
        const string secret = "secreto-de-prueba-g3-service";
        var configuration = new Dictionary<string, string?>
        {
            ["Identity:IntegrationClients:ServiceClients:0:ClientSecret"] = secret,
        };
        if (configured is not null)
        {
            configuration["Identity:RateLimits:Token"] = configured;
        }

        await using var host = await TokenValidationTests.OidcHost.CreateAsync(_cancellation, configuration: configuration);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"g3-service:{secret}")));

        // Peticiones válidas: las mal formadas se rechazan antes de llegar al limitador.
        var results = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 15; attempt++)
        {
            using var response = await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent([new("grant_type", "client_credentials"), new("scope", "identity.api")]),
                _cancellation);
            results.Add(response.StatusCode);
        }

        Assert.All(results.Take(expected), status => Assert.Equal(HttpStatusCode.OK, status));
        Assert.All(results.Skip(expected), status => Assert.Equal(HttpStatusCode.TooManyRequests, status));
    }

    [Theory]
    [InlineData("https://localhost:5173/auth/callback", true)]
    [InlineData("https://g4.example.test/auth/callback", true)]
    [InlineData("https://g4.example.test/auth/callback/", false)]
    [InlineData("https://otro.example.test/auth/callback", false)]
    public async Task AdditionalRedirectUrisAreRegisteredExactly(string redirectUri, bool accepted)
    {
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(
            _cancellation, configuration: PublishedG4("https://g4.example.test/auth/callback"));
        using var client = host.CreateClient();

        using var response = await client.GetAsync(
            QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
            {
                ["client_id"] = "g4-web",
                ["redirect_uri"] = redirectUri,
                ["response_type"] = "code",
                ["scope"] = "openid profile g4.api",
                ["state"] = "estado-g4",
                ["nonce"] = "nonce-g4",
                ["code_challenge"] = TokenValidationTests.CreateS256Challenge(new string('v', 50)),
                ["code_challenge_method"] = "S256",
            }),
            _cancellation);

        Assert.Equal(accepted ? HttpStatusCode.Redirect : HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EachClientAcceptsOnlyItsOwnReturnUris()
    {
        string[] clients = ["g2-web", "g3-web", "g4-web"];
        var configuration = new Dictionary<string, string?>();
        for (var index = 0; index < clients.Length; index++)
        {
            var section = $"Identity:IntegrationClients:WebClients:{index}";
            configuration[$"{section}:AdditionalRedirectUris:0"] = $"https://{clients[index]}.example.test/auth/callback";
            configuration[$"{section}:AdditionalPostLogoutRedirectUris:0"] = $"https://{clients[index]}.example.test/auth/logout-callback";
        }

        await using var host = await TokenValidationTests.OidcHost.CreateAsync(_cancellation, configuration: configuration);
        await using var scope = host.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

        foreach (var client in clients)
        {
            var application = await manager.FindByClientIdAsync(client, _cancellation);
            Assert.NotNull(application);
            foreach (var owner in clients)
            {
                var login = $"https://{owner}.example.test/auth/callback";
                var logout = $"https://{owner}.example.test/auth/logout-callback";
                Assert.Equal(client == owner, await manager.ValidateRedirectUriAsync(application, login, _cancellation));
                Assert.Equal(client == owner, await manager.ValidatePostLogoutRedirectUriAsync(application, logout, _cancellation));

                // Una URI de login no vale para el logout, ni al revés.
                Assert.False(await manager.ValidateRedirectUriAsync(application, logout, _cancellation));
                Assert.False(await manager.ValidatePostLogoutRedirectUriAsync(application, login, _cancellation));
            }
        }
    }

    [Theory]
    [InlineData("http://g4.example.test/auth/callback")]
    [InlineData("https://*.example.test/auth/callback")]
    public async Task UnsafeAdditionalRedirectUrisStopTheHost(string redirectUri) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => TokenValidationTests.OidcHost.CreateAsync(
            _cancellation, configuration: PublishedG4(redirectUri)));

    private static Dictionary<string, string?> PublishedG4(string redirectUri) => new()
    {
        ["Identity:IntegrationClients:WebClients:2:AdditionalRedirectUris:0"] = redirectUri,
    };

    [Fact]
    public void IncompleteOrWeakSettingsStopTheHostWithoutLeakingSecrets()
    {
        var key = NewKey();
        foreach (var settings in new[]
                 {
                     new Dictionary<string, string?> { ["Identity:Deployment:SigningKey"] = key },
                     Keys(key, key),
                     new Dictionary<string, string?> { ["Identity:Deployment:TestAccessPassword"] = "corta" },
                 })
        {
            var exception = Assert.Throws<InvalidOperationException>(() =>
                new ConfigurationBuilder().AddInMemoryCollection(settings).Build().GetDeployment());
            Assert.DoesNotContain(key, exception.Message);
            Assert.DoesNotContain("corta.", exception.Message);
        }
    }

    private async Task<string> ReadJwksAsync(Dictionary<string, string?> configuration)
    {
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(_cancellation, configuration: configuration);
        using var client = host.CreateClient();
        return await client.GetStringAsync("/.well-known/jwks.json", _cancellation);
    }

    private async Task<HttpStatusCode> StatusAsync(HttpClient client, string path, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"pruebas:{password}")));
        using var response = await client.SendAsync(request, _cancellation);
        return response.StatusCode;
    }

    private static Dictionary<string, string?> Keys(string signing, string encryption) => new()
    {
        ["Identity:Deployment:SigningKey"] = signing,
        ["Identity:Deployment:EncryptionKey"] = encryption,
    };

    private static string NewKey()
    {
        using var rsa = RSA.Create(2048);
        return Convert.ToBase64String(rsa.ExportPkcs8PrivateKey());
    }
}
