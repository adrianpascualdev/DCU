using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace G1.Identity.Client;

/// <summary>
/// Obtiene y guarda en caché tokens de servicio de G1 (Client Credentials), uno por scope y, por tanto, por audiencia.
/// </summary>
/// <remarks>Solo para backends: el secreto no debe llegar nunca a un navegador.</remarks>
/// <param name="httpClientFactory">Fábrica de clientes HTTP.</param>
/// <param name="options">Configuración de G1.</param>
/// <param name="timeProvider">Reloj.</param>
public sealed class G1ServiceTokenProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<G1IdentityOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>Nombre del cliente HTTP usado para pedir tokens.</summary>
    public const string HttpClientName = "G1.Identity.ServiceTokens";

    private readonly ConcurrentDictionary<string, CachedToken> cache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim gate = new(1, 1);
    private Uri? tokenEndpoint;

    /// <summary>Devuelve un access token vigente para el scope indicado (por ejemplo, <c>socios.api</c>).</summary>
    /// <param name="scope">Scope de recurso; determina la audiencia del token.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El access token.</returns>
    /// <exception cref="InvalidOperationException">Faltan las credenciales del cliente de servicio.</exception>
    /// <exception cref="G1IdentityApiException">G1 rechazó la petición de token.</exception>
    public async Task<string> GetAccessTokenAsync(string scope, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        var settings = options.Value;
        if (cache.TryGetValue(scope, out var cached) && cached.ExpiresAt - settings.ServiceClient.RefreshBeforeExpiry > timeProvider.GetUtcNow())
        {
            return cached.AccessToken;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (cache.TryGetValue(scope, out cached) && cached.ExpiresAt - settings.ServiceClient.RefreshBeforeExpiry > timeProvider.GetUtcNow())
            {
                return cached.AccessToken;
            }

            var token = await RequestTokenAsync(settings, scope, cancellationToken).ConfigureAwait(false);
            cache[scope] = token;
            return token.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<CachedToken> RequestTokenAsync(G1IdentityOptions settings, string scope, CancellationToken cancellationToken)
    {
        var clientId = settings.ServiceClient.ClientId;
        var clientSecret = settings.ServiceClient.ClientSecret;
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new InvalidOperationException(
                $"Configura '{G1IdentityOptions.DefaultSectionName}:ServiceClient:ClientId' y '{G1IdentityOptions.DefaultSectionName}:ServiceClient:ClientSecret' (desde el gestor de secretos).");
        }

        var http = httpClientFactory.CreateClient(HttpClientName);
        var endpoint = tokenEndpoint ??= await DiscoverTokenEndpointAsync(http, settings, cancellationToken).ConfigureAwait(false);

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["scope"] = scope,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(clientSecret)}")));

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new G1IdentityApiException(response.StatusCode, problem: null);
        }

        var body = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new G1IdentityApiException(response.StatusCode, problem: null);

        return new CachedToken(body.AccessToken, timeProvider.GetUtcNow().AddSeconds(body.ExpiresIn));
    }

    private static async Task<Uri> DiscoverTokenEndpointAsync(HttpClient http, G1IdentityOptions settings, CancellationToken cancellationToken)
    {
        var authority = settings.Authority
            ?? throw new InvalidOperationException($"Configura '{G1IdentityOptions.DefaultSectionName}:Authority' u '{G1IdentityOptions.AuthorityEnvironmentKey}'.");

        var discoveryUri = new Uri(authority.ToString().TrimEnd('/') + "/.well-known/openid-configuration");
        var discovery = await http.GetFromJsonAsync<DiscoveryDocument>(discoveryUri, cancellationToken).ConfigureAwait(false);
        return discovery?.TokenEndpoint ?? throw new InvalidOperationException("El descubrimiento de G1 no publica token_endpoint.");
    }

    private sealed record CachedToken(string AccessToken, DateTimeOffset ExpiresAt);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private sealed record DiscoveryDocument([property: JsonPropertyName("token_endpoint")] Uri? TokenEndpoint);
}

/// <summary>
/// Añade un token de servicio de G1 a cada petición del cliente HTTP.
/// </summary>
/// <param name="provider">Proveedor de tokens de servicio.</param>
/// <param name="scope">Scope de recurso del API destino.</param>
public sealed class G1ServiceTokenHandler(G1ServiceTokenProvider provider, string scope) : DelegatingHandler
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null)
        {
            var token = await provider.GetAccessTokenAsync(scope, cancellationToken).ConfigureAwait(false);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
