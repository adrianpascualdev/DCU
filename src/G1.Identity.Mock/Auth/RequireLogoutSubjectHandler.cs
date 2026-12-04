using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
    internal sealed class RequireLogoutSubjectHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateEndSessionRequestContext>
    {
        public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateEndSessionRequestContext context)
        {
            if (!string.IsNullOrWhiteSpace(context.Request.IdTokenHint)
    || !string.IsNullOrWhiteSpace(context.Request.RequestUri))
            {
                return;
            }

            var request = context.Transaction.GetHttpRequest();
            if (request is null)
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest);
                return;
            }

            var authentication = await request.HttpContext.AuthenticateAsync(
                CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            if (!authentication.Succeeded)
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest);
            }
        }
    }
}
