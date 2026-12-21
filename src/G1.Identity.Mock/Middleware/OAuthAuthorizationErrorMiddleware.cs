using System.Text;
using System.Text.Json;

namespace G1.Identity.Mock.Middleware
{
    /// <summary>
    /// Normaliza los errores OAuth del endpoint de autorización al documento JSON del contrato.
    /// OpenIddict devuelve los errores no redirigidos como texto plano; el contrato 2.0.0
    /// exige <c>application/json</c> con el esquema <c>OAuthError</c>.
    /// </summary>
    internal sealed class OAuthAuthorizationErrorMiddleware
    {
        private const string OAuthPathPrefix = @"/connect";
        private readonly RequestDelegate _next;

        /// <summary>
        /// Inicializa el middleware con el siguiente delegado del pipeline.
        /// </summary>
        /// <param name="next">Siguiente delegado del pipeline.</param>
        public OAuthAuthorizationErrorMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        /// <summary>
        /// Convierte las respuestas 400 de texto plano del endpoint de autorización a JSON estable.
        /// </summary>
        /// <param name="context">Contexto HTTP de la petición.</param>
        /// <returns>Una tarea que finaliza cuando la respuesta se ha escrito.</returns>
        public async Task InvokeAsync(HttpContext context)
        {
            if (!context.Request.Path.StartsWithSegments(OAuthPathPrefix, StringComparison.OrdinalIgnoreCase))
            {
                await _next(context).ConfigureAwait(false);
                return;
            }

            var originalBody = context.Response.Body;
            await using var buffer = new MemoryStream();
            context.Response.Body = buffer;
            try
            {
                await _next(context).ConfigureAwait(false);
            }
            finally
            {
                context.Response.Body = originalBody;
            }

            buffer.Position = 0;
            var contentType = context.Response.ContentType;
            if (context.Response.StatusCode == StatusCodes.Status400BadRequest
                && contentType is not null
                && contentType.StartsWith(@"text/plain", StringComparison.OrdinalIgnoreCase))
            {
                var text = await new StreamReader(
                    buffer,
                    Encoding.UTF8,
                    detectEncodingFromByteOrderMarks: false,
                    leaveOpen: true).ReadToEndAsync(context.RequestAborted);

                var parameters = ParseParameters(text);
                if (parameters.TryGetValue(@"error", out var error) && !string.IsNullOrWhiteSpace(error))
                {
                    var payload = JsonSerializer.SerializeToUtf8Bytes(parameters);
                    context.Response.ContentType = @"application/json; charset=utf-8";
                    context.Response.ContentLength = payload.Length;
                    await originalBody.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
                    return;
                }
            }

            await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
        }

        private static Dictionary<string, string> ParseParameters(string text)
        {
            var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.TrimEnd('\r');
                var separator = line.IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }

                var name = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (name is @"error" or @"error_description" or @"error_uri" or @"state"
                    && !string.IsNullOrWhiteSpace(value))
                {
                    parameters[name] = value;
                }
            }

            return parameters;
        }
    }
}
