using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using G1.Identity.Mock.Extensions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using SessionSettings = G1.Identity.Mock.Settings.SessionOptions;

namespace G1.Identity.Mock.Endpoints
{
    /// <summary>
    /// Publica el selector mock del host en una ruta interna no versionada, solo en Development/Testing.
    /// </summary>
    internal sealed class SelectorEndpointDefinition : IEndpointDefinition
    {
        private const string ErrorPageTemplate =
            "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\">" +
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            "<title>{0}</title></head><body><main><h1>{1}</h1><p>{2}</p></main></body></html>";

        private const string InvalidRequestTitle = "Solicitud no válida";
        private const string InvalidRequestHeading = "No se pudo continuar con el acceso";
        private const string InvalidRequestMessage =
            "La solicitud no es válida o ha caducado. Cierra esta página y vuelve a iniciar el acceso desde la aplicación que lo solicitó.";

        private const string ForbiddenTitle = "Acceso no permitido";
        private const string ForbiddenHeading = "No se pudo seleccionar la persona";
        private const string ForbiddenMessage =
            "La persona seleccionada no está disponible. Cierra esta página y vuelve a elegir una persona desde la aplicación que inició el acceso.";

        private const string UnavailableTitle = "Servicio no disponible";
        private const string UnavailableHeading = "El selector no está disponible temporalmente";
        private const string UnavailableMessage =
            "Vuelve a intentarlo en unos minutos. Si el problema continúa, contacta con soporte.";

        private const string BrowserIdProperty = "browser_id";

        /// <summary>Solicitud de autorización para la que la persona se ha identificado.</summary>
        internal const string LoginRequestProperty = "login_request";

        /// <inheritdoc />
        public void RegisterEndpoints(WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);

            if (!IsSelectorEnabled(app.Environment))
            {
                return;
            }

            var selector = app.MapGroup(Constants.Paths.Selector)
                .WithTags("Selector")
                .ExcludeFromDescription();

            selector.MapGet(string.Empty, ShowAsync);
            selector.MapPost(string.Empty, SubmitAsync);
        }

        /// <summary>
        /// Indica si el selector puede publicarse en el entorno indicado.
        /// </summary>
        /// <param name="environment">Entorno de ejecución.</param>
        /// <returns><see langword="true"/> únicamente en Development o Testing.</returns>
        internal static bool IsSelectorEnabled(IHostEnvironment environment)
        {
            ArgumentNullException.ThrowIfNull(environment);

            return environment.IsDevelopment()
                || string.Equals(
                    environment.EnvironmentName,
                    Constants.Environments.Testing,
                    StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<IResult> ShowAsync(
            HttpContext context,
            IWebHostEnvironment environment,
            IAuthorizationContextBinder binder,
            IAuthorizationContextValidator validator,
            IAntiforgery antiforgery,
            IServiceProvider services,
            CancellationToken cancellationToken)
        {
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;

            var requestUri = context.Request.Query[@"requestUri"].ToString();
            var clientId = context.Request.Query[@"clientId"].ToString();

            if (!await validator.IsValidAsync(requestUri, clientId, cancellationToken).ConfigureAwait(false)
                || !await binder.MatchesAsync(context, requestUri, clientId, cancellationToken).ConfigureAwait(false))
            {
                return InvalidRequest(context);
            }

            var webRoot = environment.WebRootPath
                ?? Path.Combine(environment.ContentRootPath, "wwwroot");
            var indexPath = Path.Combine(webRoot, "selector", "index.html");
            if (!File.Exists(indexPath))
            {
                return Unavailable(context);
            }

            var html = await File.ReadAllTextAsync(indexPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            const string rootElement = @"<div id=""root""></div>";
            if (!html.Contains(rootElement, StringComparison.Ordinal))
            {
                return Unavailable(context);
            }

            // El formulario del selector publica en el mismo origen, pero la respuesta 303 puede
            // encadenar una redirección al redirect_uri validado por OpenIddict. Solo ese origen
            // se añade a form-action y solo cuando el HTML del formulario se ha podido validar;
            // las respuestas 303, los errores y el resto de respuestas conservan la CSP estricta.
            var redirectOrigin = await TryGetValidatedRedirectOriginAsync(
                context, services, binder, requestUri, clientId, cancellationToken).ConfigureAwait(false);
            if (redirectOrigin is not null)
            {
                context.Response.Headers[Constants.Headers.ContentSecurityPolicy] =
                    Constants.SecurityHeaders.BuildSelectorContentSecurityPolicy(redirectOrigin);
            }

            var tokens = antiforgery.GetAndStoreTokens(context);
            var rootWithContext = string.Concat(
                @"<div id=""root"" ",
                Constants.Selector.RequestUriAttribute,
                @"=""",
                HtmlEncoder.Default.Encode(requestUri),
                @""" ",
                Constants.Selector.ClientIdAttribute,
                @"=""",
                HtmlEncoder.Default.Encode(clientId),
                @""" ",
                Constants.Selector.AntiforgeryAttribute,
                @"=""",
                HtmlEncoder.Default.Encode(tokens.RequestToken ?? string.Empty),
                @"""></div>");

            html = html
                .Replace(rootElement, rootWithContext, StringComparison.Ordinal)
                .Replace(
                    @"src=""./assets/",
                    $@"src=""{Constants.Paths.SelectorAssets}/assets/",
                    StringComparison.Ordinal)
                .Replace(
                    @"href=""./assets/",
                    $@"href=""{Constants.Paths.SelectorAssets}/assets/",
                    StringComparison.Ordinal);

            return Results.Text(html, @"text/html", Encoding.UTF8);
        }

        private static async Task<IResult> SubmitAsync(
            HttpContext context,
            IAuthorizationContextBinder binder,
            IAuthorizationContextValidator validator,
            IAntiforgery antiforgery,
            IAuthenticationSchemeProvider schemes,
            TimeProvider time,
            IServiceProvider services,
            CancellationToken cancellationToken)
        {
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;

            try
            {
                await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
            }
            catch (AntiforgeryValidationException)
            {
                return InvalidRequest(context);
            }

            if (!context.Request.HasFormContentType)
            {
                return InvalidRequest(context);
            }

            var form = await context.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);

            // La selección de identidad solo se acepta por POST y nunca desde una URL de retorno.
            if (form.ContainsKey(@"returnUrl")
                || form.ContainsKey(@"return_url")
                || form.ContainsKey(@"redirect_uri"))
            {
                return InvalidRequest(context);
            }

            var requestUri = form[@"requestUri"].ToString();
            var clientId = form[@"clientId"].ToString();
            var personaKey = form[@"personaKey"].ToString();

            if (string.IsNullOrWhiteSpace(personaKey) || personaKey.Length > 128)
            {
                return InvalidRequest(context);
            }

            if (!await validator.IsValidAsync(requestUri, clientId, cancellationToken).ConfigureAwait(false)
                || !await binder.TryConsumeAsync(context, requestUri, clientId, cancellationToken).ConfigureAwait(false))
            {
                return InvalidRequest(context);
            }

            // DEV3 es responsable de esta implementación; si aún no está registrada, fallamos cerrados.
            var personas = services.GetService<IPersonaSelectionValidator>();
            if (personas is null)
            {
                return Unavailable(context);
            }

            var principal = await personas.ValidateAsync(personaKey, cancellationToken).ConfigureAwait(false);
            if (principal is null
                || (principal.FindFirst(OpenIddictConstants.Claims.Subject) is null
                    && principal.FindFirst(ClaimTypes.NameIdentifier) is null))
            {
                return Forbidden(context);
            }

            if (await schemes.GetSchemeAsync(CookieAuthenticationDefaults.AuthenticationScheme)
                    .ConfigureAwait(false) is null)
            {
                return Unavailable(context);
            }

            await SignInBrowserAsync(context, principal, time, requestUri).ConfigureAwait(false);

            // Destino fijo construido por el servidor: ningún parámetro del formulario controla la URL.
            // 303 evita que una recarga repita el POST de selección.
            var location = QueryHelpers.AddQueryString(
                context.Request.PathBase + Constants.Paths.Authorize,
                new Dictionary<string, string?>
                {
                    [@"client_id"] = clientId,
                    [@"request_uri"] = requestUri,
                });
            context.Response.Headers.Location = location;

            return Results.StatusCode(StatusCodes.Status303SeeOther);
        }

        /// <summary>Emite la cookie SSO y conserva el identificador del navegador si la persona no cambia.</summary>
        internal static async Task SignInBrowserAsync(
            HttpContext context, ClaimsPrincipal principal, TimeProvider time, string requestUri)
        {
            var existingAuthentication = await context.AuthenticateAsync(
                CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            string? browserId = null;
            existingAuthentication.Properties?.Items.TryGetValue(BrowserIdProperty, out browserId);
            if (string.IsNullOrWhiteSpace(browserId)
                || !string.Equals(
                    existingAuthentication.Principal?.FindFirst(OpenIddictConstants.Claims.Subject)?.Value
                        ?? existingAuthentication.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                    principal.FindFirst(OpenIddictConstants.Claims.Subject)?.Value
                        ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                    StringComparison.Ordinal))
            {
                browserId = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            }

            // La sesión SSO dura lo que la inactividad permitida (D-004), no los 5 minutos del formulario del selector.
            var session = context.RequestServices.GetRequiredService<IOptions<SessionSettings>>().Value;
            var properties = new AuthenticationProperties
            {
                IsPersistent = false,
                ExpiresUtc = time.GetUtcNow().Add(session.IdleTimeout),
            };
            properties.Items[BrowserIdProperty] = browserId;
            properties.Items[LoginRequestProperty] = requestUri;

            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal,
                properties).ConfigureAwait(false);
        }

        private static IResult InvalidRequest(HttpContext context) => Error(
            context,
            StatusCodes.Status400BadRequest,
            InvalidRequestTitle,
            InvalidRequestHeading,
            InvalidRequestMessage);

        private static IResult Forbidden(HttpContext context) => Error(
            context,
            StatusCodes.Status403Forbidden,
            ForbiddenTitle,
            ForbiddenHeading,
            ForbiddenMessage);

        private static IResult Unavailable(HttpContext context) => Error(
            context,
            StatusCodes.Status503ServiceUnavailable,
            UnavailableTitle,
            UnavailableHeading,
            UnavailableMessage);

        private static IResult Error(
            HttpContext context,
            int statusCode,
            string title,
            string heading,
            string message)
        {
            context.Response.StatusCode = statusCode;

            var html = string.Format(
                CultureInfo.InvariantCulture,
                ErrorPageTemplate,
                HtmlEncoder.Default.Encode(title),
                HtmlEncoder.Default.Encode(heading),
                HtmlEncoder.Default.Encode(message));
            return Results.Text(html, Constants.ContentTypes.Html, Encoding.UTF8);
        }

        /// <summary>
        /// Obtiene el origen del <c>redirect_uri</c> validado por OpenIddict cuando es distinto del selector.
        /// </summary>
        /// <remarks>
        /// El request token se persiste cifrado (JWE), por lo que la URI no se lee del token: se toma
        /// de la solicitud OpenIddict ya validada conservada por el enlazador del flujo y se vuelve a
        /// validar contra la aplicación registrada. Un mismo origen conserva la CSP estricta; un
        /// origen no registrado también falla cerrado.
        /// </remarks>
        internal static async Task<string?> TryGetValidatedRedirectOriginAsync(
            HttpContext context,
            IServiceProvider services,
            IAuthorizationContextBinder binder,
            string requestUri,
            string clientId,
            CancellationToken cancellationToken)
        {
            var redirectUri = binder.GetRedirectUri(requestUri, clientId);
            if (string.IsNullOrWhiteSpace(redirectUri)
                || !AuthorizationContextBinder.TryGetIdentifier(requestUri, out var identifier)
                || !Uri.TryCreate(redirectUri, UriKind.Absolute, out var redirect)
                || (redirect.Scheme != Uri.UriSchemeHttps && redirect.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(redirect.UserInfo)
                || !string.IsNullOrEmpty(redirect.Fragment))
            {
                return null;
            }

            var tokens = services.GetService<IOpenIddictTokenManager>();
            var applications = services.GetService<IOpenIddictApplicationManager>();
            if (tokens is null || applications is null)
            {
                return null;
            }

            var token = await tokens.FindByReferenceIdAsync(identifier, cancellationToken).ConfigureAwait(false);
            if (token is null)
            {
                return null;
            }

            var applicationId = await tokens.GetApplicationIdAsync(token, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(applicationId))
            {
                return null;
            }

            var application = await applications.FindByIdAsync(applicationId, cancellationToken).ConfigureAwait(false);
            if (application is null
                || !await applications.ValidateRedirectUriAsync(
                        application,
                        redirectUri,
                        cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (!Uri.TryCreate(
                    $"{context.Request.Scheme}://{context.Request.Host}",
                    UriKind.Absolute,
                    out var selectorUri))
            {
                return null;
            }

            var redirectOrigin = redirect.GetLeftPart(UriPartial.Authority);
            return string.Equals(
                redirectOrigin,
                selectorUri.GetLeftPart(UriPartial.Authority),
                StringComparison.OrdinalIgnoreCase)
                ? null
                : redirectOrigin;
        }
    }
}
