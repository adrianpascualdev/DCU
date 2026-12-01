using OpenIddict.Server;
using Microsoft.AspNetCore.Http;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Emite la respuesta vacía exigida por RFC 7009 tras una revocación correcta.
    /// </summary>
    internal sealed class EmptyRevocationResponseHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyRevocationResponseContext>
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        /// <summary>
        /// Inicializa el manejador con el contexto HTTP de la petición de revocación actual.
        /// </summary>
        public EmptyRevocationResponseHandler(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        }

        /// <inheritdoc />
        public ValueTask HandleAsync(OpenIddictServerEvents.ApplyRevocationResponseContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (!string.IsNullOrWhiteSpace(context.Response.Error))
            {
                return default;
            }

            var response = _httpContextAccessor.HttpContext?.Response;
            if (response is null)
            {
                return default;
            }

            response.StatusCode = StatusCodes.Status200OK;
            response.ContentLength = 0;
            context.HandleRequest();
            return default;
        }
    }
}
