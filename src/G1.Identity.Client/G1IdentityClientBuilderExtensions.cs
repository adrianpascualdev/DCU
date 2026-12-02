using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.Client;

/// <summary>
/// Extensiones de los clientes HTTP que llaman a G1 o, con un token de G1, a otros módulos.
/// </summary>
public static class G1IdentityClientBuilderExtensions
{
    /// <summary>
    /// Reenvía el access token Bearer de la petición entrante. Úsalo para llamadas en nombre del usuario,
    /// por ejemplo <c>GetDelegationAsync</c>; el token debe tener audiencia <c>identity-api</c>.
    /// </summary>
    /// <param name="builder">Builder del cliente HTTP.</param>
    /// <returns>El mismo builder.</returns>
    public static IHttpClientBuilder ForwardCurrentUserAccessToken(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient<ForwardAccessTokenHandler>();
        return builder.AddHttpMessageHandler<ForwardAccessTokenHandler>();
    }

    /// <summary>
    /// Añade a cada petición un token de servicio de G1 (Client Credentials) para el scope indicado.
    /// Requiere <c>AddG1ServiceTokens</c> o <c>AddG1IdentityClient</c>.
    /// </summary>
    /// <param name="builder">Builder del cliente HTTP (hacia G1, G2 o G3).</param>
    /// <param name="scope">Scope del API destino: <c>identity.api</c> (por defecto), <c>deportiva.api</c> o <c>socios.api</c>.</param>
    /// <returns>El mismo builder.</returns>
    /// <example>
    /// <code>
    /// builder.Services.AddG1ServiceTokens(builder.Configuration);
    /// builder.Services.AddHttpClient("socios", c => c.BaseAddress = new(sociosUrl))
    ///        .UseG1ServiceCredentials(G1Scopes.SociosApi);
    /// </code>
    /// </example>
    public static IHttpClientBuilder UseG1ServiceCredentials(this IHttpClientBuilder builder, string scope = G1Scopes.IdentityApi)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        return builder.AddHttpMessageHandler(services => new G1ServiceTokenHandler(services.GetRequiredService<G1ServiceTokenProvider>(), scope));
    }
}

/// <summary>
/// Copia el encabezado <c>Authorization: Bearer</c> de la petición entrante a las llamadas salientes.
/// </summary>
/// <param name="httpContextAccessor">Acceso a la petición entrante.</param>
public sealed class ForwardAccessTokenHandler(IHttpContextAccessor httpContextAccessor) : DelegatingHandler
{
    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null
            && AuthenticationHeaderValue.TryParse(httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString(), out var incoming)
            && string.Equals(incoming.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.Authorization = incoming;
        }

        return base.SendAsync(request, cancellationToken);
    }
}
