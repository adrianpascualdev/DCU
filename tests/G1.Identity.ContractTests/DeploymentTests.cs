using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G1.Identity.Mock.Hosting;
using Microsoft.Extensions.Configuration;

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

    [Fact]
    public async Task TokenLimitCanBeRaisedByConfiguration()
    {
        await using var host = await TokenValidationTests.OidcHost.CreateAsync(
            _cancellation,
            configuration: new Dictionary<string, string?> { ["Identity:RateLimits:Token"] = "50" });
        using var client = host.CreateClient();

        for (var attempt = 0; attempt < 15; attempt++)
        {
            using var response = await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent([new("grant_type", "client_credentials")]),
                _cancellation);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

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
