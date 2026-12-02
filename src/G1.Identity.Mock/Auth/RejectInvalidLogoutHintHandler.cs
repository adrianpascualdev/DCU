using Microsoft.AspNetCore;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
    internal sealed class RejectInvalidLogoutHintHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessAuthenticationContext>
    {
        public ValueTask HandleAsync(OpenIddictServerEvents.ProcessAuthenticationContext context)
        {
            if (context.Transaction.GetHttpRequest() is { HttpContext: { } httpContext }
                && httpContext.GetOpenIddictServerEndpointType() == OpenIddictServerEndpointType.EndSession
                && !string.IsNullOrWhiteSpace(context.Request?.IdTokenHint))
            {
                context.RejectIdentityToken = true;
            }

            return default;
        }
    }
}
