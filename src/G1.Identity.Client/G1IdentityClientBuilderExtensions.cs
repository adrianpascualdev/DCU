using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.Client;

/// <summary>
/// Extensiones del builder del cliente HTTP de G1.
/// </summary>
public static class G1IdentityClientBuilderExtensions
{
    /// <summary>
    /// Reenvía a G1 el access token Bearer de la petición entrante, para que G1 aplique los permisos del usuario.
    /// </summary>
    /// <param name="builder">Builder devuelto por <c>AddG1IdentityClient</c>.</param>
    /// <returns>El mismo builder.</returns>
    public static IHttpClientBuilder ForwardCurrentUserAccessToken(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddTransient<ForwardAccessTokenHandler>();
        return builder.AddHttpMessageHandler<ForwardAccessTokenHandler>();
    }
}

/// <summary>
/// Copia el encabezado <c>Authorization: Bearer</c> de la petición entrante a las llamadas a G1.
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
