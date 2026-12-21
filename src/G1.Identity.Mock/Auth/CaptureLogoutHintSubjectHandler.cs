using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
        internal sealed class CaptureLogoutHintSubjectHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateEndSessionRequestContext>
        {
            public ValueTask HandleAsync(OpenIddictServerEvents.ValidateEndSessionRequestContext context)
            {
                if (context.IdentityTokenHintPrincipal is { } principal
                    && principal.FindFirst(OpenIddictConstants.Claims.Subject)?.Value is { Length: > 0 } subject
                    && principal.FindFirst(Constants.Claims.SessionId)?.Value is { Length: > 0 } sessionId
                    && TryGetClientId(principal, out var clientId)
                    && !string.IsNullOrWhiteSpace(clientId)
                    && context.Transaction.GetHttpRequest() is { HttpContext: { } httpContext })
                {
                    httpContext.Items[RestoreLogoutConfirmationRequestHandler.ValidatedHintSubjectItem] =
                        new RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint(subject, sessionId, clientId);
                }

            return default;
        }

        private static bool TryGetClientId(System.Security.Claims.ClaimsPrincipal principal, out string? clientId)
        {
            clientId = principal.FindFirst(OpenIddictConstants.Claims.AuthorizedParty)?.Value;
            if (!string.IsNullOrWhiteSpace(clientId))
            {
                return true;
            }

            var audiences = principal.GetAudiences().ToArray();
            if (audiences.Length != 1 || string.IsNullOrWhiteSpace(audiences[0]))
            {
                return false;
            }

            clientId = audiences[0];
            return true;
        }
    }
}
