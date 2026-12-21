using System.Text;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.WebUtilities;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>
    /// Páginas internas de cuenta, fuera de la API versionada. Solo se publican con las cuentas locales activadas.
    /// </summary>
    internal sealed class AccountEndpoints : IEndpointDefinition
    {
        internal const string LoginPath = @"/identity/account/login";
        internal const string RegisterPath = @"/identity/account/register";
        internal const string ConfirmEmailPath = @"/identity/account/confirm-email";
        internal const string ForgotPasswordPath = @"/identity/account/forgot-password";
        internal const string ResetPasswordPath = @"/identity/account/reset-password";
        internal const string StylesPath = @"/identity/account/styles.css";

        private const string ExpiredFlow =
            "La solicitud de acceso no es válida o ha caducado. Vuelve a la aplicación e inicia sesión de nuevo.";

        // Un único mensaje para correo inexistente, contraseña incorrecta, cuenta bloqueada y correo sin confirmar.
        private const string LoginRejected =
            "No has podido entrar. Revisa el correo y la contraseña. Si acabas de registrarte, confirma antes tu correo con el enlace "
            + "que te hemos enviado. Tras varios intentos fallidos hay que esperar unos minutos.";

        /// <inheritdoc />
        public void RegisterEndpoints(WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);
            if (!app.Configuration.GetLocalAccounts().Enabled)
            {
                return;
            }

            var pages = app.MapGroup(string.Empty).ExcludeFromDescription().AddEndpointFilter(ProtectAsync);
            pages.MapGet(StylesPath, () => Results.Text(AccountPages.Styles, @"text/css", Encoding.UTF8));
            pages.MapGet(LoginPath, ShowLoginAsync);
            pages.MapGet(RegisterPath, (HttpContext context, IAntiforgery antiforgery) =>
                Html(RegisterPage(context, antiforgery)));
            pages.MapGet(ForgotPasswordPath, (HttpContext context, IAntiforgery antiforgery) =>
                Html(ForgotPage(context, antiforgery)));
            pages.MapGet(ConfirmEmailPath, ShowConfirm);
            pages.MapGet(ResetPasswordPath, (HttpContext context, IAntiforgery antiforgery, string? userId, string? code) =>
                Html(ResetPage(context, antiforgery, userId, code)));

            var submissions = pages.MapGroup(string.Empty).RequireRateLimiting(LocalAccountsExtensions.RateLimitPolicy);
            submissions.MapPost(LoginPath, LoginAsync);
            submissions.MapPost(RegisterPath, RegisterAsync);
            submissions.MapPost(ConfirmEmailPath, ConfirmAsync);
            submissions.MapPost(ForgotPasswordPath, ForgotAsync);
            submissions.MapPost(ResetPasswordPath, ResetAsync);
        }

        private static async ValueTask<object?> ProtectAsync(
            EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
        {
            var context = invocation.HttpContext;
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
            context.Response.Headers[Constants.Headers.ContentSecurityPolicy] =
                Constants.SecurityHeaders.SelectorContentSecurityPolicy;
            if (HttpMethods.IsPost(context.Request.Method))
            {
                if (!context.Request.HasFormContentType)
                {
                    return Invalid("La solicitud no es válida.");
                }

                try
                {
                    await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                }
                catch (AntiforgeryValidationException)
                {
                    return Invalid("La página ha caducado. Vuelve a abrirla e inténtalo de nuevo.");
                }
            }

            return await next(invocation);
        }

        private static async Task<IResult> ShowLoginAsync(
            HttpContext context,
            IAntiforgery antiforgery,
            IAuthorizationContextValidator validator,
            IAuthorizationContextBinder binder,
            string? requestUri,
            string? clientId,
            CancellationToken cancellationToken)
        {
            return await IsFlowValidAsync(context, validator, binder, requestUri, clientId, cancellationToken)
                ? await LoginPageAsync(context, antiforgery, binder, requestUri!, clientId!, null, null, cancellationToken)
                : Invalid(ExpiredFlow);
        }

        private static async Task<IResult> LoginAsync(
            HttpContext context,
            IAntiforgery antiforgery,
            IAuthorizationContextValidator validator,
            IAuthorizationContextBinder binder,
            LocalAccountService accounts,
            TimeProvider time,
            CancellationToken cancellationToken)
        {
            var form = await context.Request.ReadFormAsync(cancellationToken);
            var requestUri = form[@"requestUri"].ToString();
            var clientId = form[@"clientId"].ToString();
            if (!await IsFlowValidAsync(context, validator, binder, requestUri, clientId, cancellationToken))
            {
                return Invalid(ExpiredFlow);
            }

            var email = form[@"email"].ToString();
            var principal = await accounts.LoginAsync(email, form[@"password"], cancellationToken);
            if (principal is null)
            {
                return await LoginPageAsync(
                    context, antiforgery, binder, requestUri, clientId, email, LoginRejected, cancellationToken);
            }

            // La vinculación se consume solo tras un login correcto, para poder reintentar la contraseña.
            if (!await binder.TryConsumeAsync(context, requestUri, clientId, cancellationToken))
            {
                return Invalid(ExpiredFlow);
            }

            await SelectorEndpointDefinition.SignInBrowserAsync(context, principal, time, requestUri);
            context.Response.Headers.Location = QueryHelpers.AddQueryString(
                context.Request.PathBase + Constants.Paths.Authorize,
                new Dictionary<string, string?> { [@"client_id"] = clientId, [@"request_uri"] = requestUri });
            return Results.StatusCode(StatusCodes.Status303SeeOther);
        }

        private static async Task<IResult> RegisterAsync(
            HttpContext context, IAntiforgery antiforgery, LocalAccountService accounts, CancellationToken cancellationToken)
        {
            var form = await context.Request.ReadFormAsync(cancellationToken);
            var name = form[@"displayName"].ToString();
            var email = form[@"email"].ToString();
            var errors = await accounts.RegisterAsync(
                name, email, form[@"password"], form[@"adult"] == @"yes", cancellationToken);
            return errors.Count > 0
                ? Html(RegisterPage(context, antiforgery, name, email, errors), StatusCodes.Status400BadRequest)
                : Html(AccountPages.Page(
                    "Revisa tu correo",
                    "<p>Si el correo es válido, te hemos enviado un mensaje para activar la cuenta. "
                        + "Después, vuelve a la aplicación e inicia sesión.</p>"));
        }

        // Se confirma con un botón: los antivirus y clientes de correo abren los enlaces por su cuenta.
        private static IResult ShowConfirm(HttpContext context, IAntiforgery antiforgery, string? userId, string? code) =>
            Html(AccountPages.Page("Confirma tu correo", AccountPages.Form(
                ConfirmEmailPath,
                antiforgery.GetAndStoreTokens(context),
                AccountPages.Hidden(@"userId", userId) + AccountPages.Hidden(@"code", code),
                "Confirmar correo")));

        private static async Task<IResult> ConfirmAsync(
            HttpContext context, LocalAccountService accounts, CancellationToken cancellationToken)
        {
            var form = await context.Request.ReadFormAsync(cancellationToken);
            return await accounts.ConfirmEmailAsync(form[@"userId"], form[@"code"], cancellationToken)
                ? Html(AccountPages.Page(
                    "Correo confirmado",
                    "<p>Tu cuenta está activa. Vuelve a la aplicación e inicia sesión.</p>"))
                : Invalid("El enlace no es válido, ha caducado o ya se ha usado. Si tu cuenta sigue sin confirmar, inicia sesión y te enviaremos otro.");
        }

        private static async Task<IResult> ForgotAsync(
            HttpContext context, LocalAccountService accounts, CancellationToken cancellationToken)
        {
            var form = await context.Request.ReadFormAsync(cancellationToken);
            await accounts.RequestPasswordResetAsync(form[@"email"], cancellationToken);
            return Html(AccountPages.Page(
                "Revisa tu correo",
                "<p>Si hay una cuenta con ese correo, te hemos enviado un enlace para cambiar la contraseña.</p>"));
        }

        private static async Task<IResult> ResetAsync(
            HttpContext context, IAntiforgery antiforgery, LocalAccountService accounts, CancellationToken cancellationToken)
        {
            var form = await context.Request.ReadFormAsync(cancellationToken);
            var errors = await accounts.ResetPasswordAsync(form[@"userId"], form[@"code"], form[@"password"]);
            return errors.Count > 0
                ? Html(
                    ResetPage(context, antiforgery, form[@"userId"], form[@"code"], errors),
                    StatusCodes.Status400BadRequest)
                : Html(AccountPages.Page(
                    "Contraseña cambiada",
                    "<p>Vuelve a la aplicación e inicia sesión con tu contraseña nueva.</p>"));
        }

        private static async Task<IResult> LoginPageAsync(
            HttpContext context,
            IAntiforgery antiforgery,
            IAuthorizationContextBinder binder,
            string requestUri,
            string clientId,
            string? email,
            string? error,
            CancellationToken cancellationToken)
        {
            // El 303 posterior puede acabar en el redirect_uri registrado, que form-action debe permitir.
            var redirectOrigin = await SelectorEndpointDefinition.TryGetValidatedRedirectOriginAsync(
                context, context.RequestServices, binder, requestUri, clientId, cancellationToken);
            if (redirectOrigin is not null)
            {
                context.Response.Headers[Constants.Headers.ContentSecurityPolicy] =
                    Constants.SecurityHeaders.BuildSelectorContentSecurityPolicy(redirectOrigin);
            }

            var body = AccountPages.Form(
                    LoginPath,
                    antiforgery.GetAndStoreTokens(context),
                    AccountPages.Hidden(@"requestUri", requestUri)
                        + AccountPages.Hidden(@"clientId", clientId)
                        + AccountPages.Input(@"email", "Correo", @"email", @"username", email)
                        + AccountPages.Input(@"password", "Contraseña", @"password", @"current-password"),
                    "Entrar")
                + $"<p><a href=\"{ForgotPasswordPath}\">He olvidado mi contraseña</a></p>"
                + $"<p><a href=\"{RegisterPath}\">Crear una cuenta</a></p>";
            if (SelectorEndpointDefinition.IsSelectorEnabled(
                    context.RequestServices.GetRequiredService<IWebHostEnvironment>()))
            {
                var selector = QueryHelpers.AddQueryString(
                    Constants.Paths.Selector,
                    new Dictionary<string, string?> { [@"clientId"] = clientId, [@"requestUri"] = requestUri });
                body += $"<p><a href=\"{AccountPages.Encode(selector)}\">Entrar con una persona de prueba</a></p>";
            }

            return Html(
                AccountPages.Page("Inicia sesión", body, error is null ? null : [error]),
                error is null ? StatusCodes.Status200OK : StatusCodes.Status401Unauthorized);
        }

        private static string RegisterPage(
            HttpContext context,
            IAntiforgery antiforgery,
            string? name = null,
            string? email = null,
            IReadOnlyCollection<string>? errors = null)
        {
            var minimum = context.RequestServices.GetRequiredService<IConfiguration>().GetLocalAccounts().PasswordMinimumLength;
            return AccountPages.Page(
                "Crea tu cuenta",
                AccountPages.Form(
                    RegisterPath,
                    antiforgery.GetAndStoreTokens(context),
                    AccountPages.Input(@"displayName", "Nombre", @"text", @"name", name)
                        + AccountPages.Input(@"email", "Correo", @"email", @"email", email)
                        + AccountPages.Input(
                            @"password", "Contraseña", @"password", @"new-password", hint: $"Al menos {minimum} caracteres.")
                        + "<div class=\"field check\"><input id=\"adult\" name=\"adult\" type=\"checkbox\" value=\"yes\" required> "
                        + "<label for=\"adult\">Tengo 18 años o más</label></div>",
                    "Crear cuenta"),
                errors);
        }

        private static string ForgotPage(HttpContext context, IAntiforgery antiforgery) => AccountPages.Page(
            "Recupera tu contraseña",
            AccountPages.Form(
                ForgotPasswordPath,
                antiforgery.GetAndStoreTokens(context),
                AccountPages.Input(@"email", "Correo", @"email", @"username"),
                "Enviar enlace"));

        private static string ResetPage(
            HttpContext context,
            IAntiforgery antiforgery,
            string? userId,
            string? code,
            IReadOnlyCollection<string>? errors = null) =>
            AccountPages.Page(
                "Elige una contraseña nueva",
                AccountPages.Form(
                    ResetPasswordPath,
                    antiforgery.GetAndStoreTokens(context),
                    AccountPages.Hidden(@"userId", userId)
                        + AccountPages.Hidden(@"code", code)
                        + AccountPages.Input(@"password", "Contraseña nueva", @"password", @"new-password"),
                    "Cambiar contraseña"),
                errors);

        private static async Task<bool> IsFlowValidAsync(
            HttpContext context,
            IAuthorizationContextValidator validator,
            IAuthorizationContextBinder binder,
            string? requestUri,
            string? clientId,
            CancellationToken cancellationToken) =>
            !string.IsNullOrEmpty(requestUri)
            && !string.IsNullOrEmpty(clientId)
            && await validator.IsValidAsync(requestUri, clientId, cancellationToken)
            && await binder.MatchesAsync(context, requestUri, clientId, cancellationToken);

        private static IResult Invalid(string message) => Html(
            AccountPages.Page("No se puede continuar", $"<p>{AccountPages.Encode(message)}</p>"),
            StatusCodes.Status400BadRequest);

        private static IResult Html(string html, int status = StatusCodes.Status200OK) =>
            Results.Text(html, Constants.ContentTypes.Html, Encoding.UTF8, status);
    }
}
