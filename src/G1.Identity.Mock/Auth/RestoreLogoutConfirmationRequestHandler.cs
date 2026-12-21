using G1.Identity.Mock.Endpoints;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace G1.Identity.Mock.Auth
{
    internal sealed class RestoreLogoutConfirmationRequestHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractEndSessionRequestContext>
    {
        internal const string ConfirmationIdField = "confirmationId";
        internal const string SessionIdField = "sessionId";
        internal const string PendingConfirmationItem = "logout_confirmation";
        internal const string ValidatedHintSubjectItem = "logout_hint_subject";
        private const string BrowserIdProperty = "browser_id";

        private readonly IAntiforgery _antiforgery;
        private readonly ILogoutConfirmationContextStore _confirmations;

        public RestoreLogoutConfirmationRequestHandler(
            IAntiforgery antiforgery,
            ILogoutConfirmationContextStore confirmations)
        {
            _antiforgery = antiforgery;
            _confirmations = confirmations;
        }

        public async ValueTask HandleAsync(OpenIddictServerEvents.ExtractEndSessionRequestContext context)
        {
            var httpRequest = context.Transaction.GetHttpRequest();
            if (httpRequest is null
                || httpRequest.HttpContext is null
                || (httpRequest.HttpContext is not { } httpContext)
                || !HttpMethods.IsPost(httpContext.Request.Method)
                || !httpContext.Request.HasFormContentType)
            {
                return;
            }

            // La validación antiforgery se vincula a la identidad de HttpContext.User.
            // Con G1.Smart como esquema por defecto, la cookie debe autenticarse antes
            // de validar el token para que GET y POST usen la misma identidad.
            var authentication = await httpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            if (authentication.Succeeded && authentication.Principal is not null)
            {
                httpContext.User = authentication.Principal;
            }

            try
            {
                await _antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
            }
            catch (AntiforgeryValidationException)
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest);
                return;
            }

            var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted).ConfigureAwait(false);
            var confirmationId = form[ConfirmationIdField].ToString();
            var sessionId = form[SessionIdField].ToString();
            var userId = authentication.Principal?.FindFirst(OpenIddictConstants.Claims.Subject)?.Value;
            string? browserId = null;
            authentication.Properties?.Items.TryGetValue(BrowserIdProperty, out browserId);
            if (string.IsNullOrWhiteSpace(sessionId)
                || !_confirmations.TryRestore(confirmationId, httpContext, out var request)
                || request is null)
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest);
                return;
            }

            context.Request = request;
            httpContext.Items[PendingConfirmationItem] = new PendingLogoutConfirmation(
                confirmationId,
                userId ?? (httpContext.Items[ValidatedHintSubjectItem] as ValidatedLogoutHint)?.Subject ?? string.Empty,
                browserId,
                sessionId,
                request.ClientId);
        }

        internal sealed record PendingLogoutConfirmation(
            string ConfirmationId,
            string UserId,
            string? BrowserId,
            string SessionId,
            string? ClientId);

        internal sealed record ValidatedLogoutHint(string Subject, string SessionId, string ClientId);
    }
}
