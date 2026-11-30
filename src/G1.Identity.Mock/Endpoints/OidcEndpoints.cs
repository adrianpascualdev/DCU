using System.Security.Claims;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace G1.Identity.Mock.Endpoints
{
    /// <summary>
    /// Endpoints OIDC delegados a OpenIddict para el mock de identidad.
    /// </summary>
    internal sealed class OidcEndpoints : IEndpointDefinition
    {
        /// <inheritdoc />
        public void RegisterEndpoints(WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);

            app.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync)
                .RequireRateLimiting(Constants.Policies.Authorization)
                .WithTags("OIDC");
            app.MapPost("/connect/token", TokenAsync)
                .RequireRateLimiting(Constants.Policies.Token)
                .WithTags("OIDC");
            app.MapMethods("/connect/userinfo", [HttpMethods.Get, HttpMethods.Post], (Delegate)UserInfoAsync)
                .WithTags("OIDC");
            app.MapMethods("/connect/logout", [HttpMethods.Get, HttpMethods.Post], LogoutAsync)
                .WithTags("OIDC");
        }

        private static async Task<IResult> AuthorizeAsync(
            HttpContext context,
            G1IdentityDbContext database,
            ISessionService sessions,
            IAuthorizationContextBinder binder,
            CancellationToken cancellationToken)
        {
            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (!authentication.Succeeded)
            {
                if (!await binder.BindContextAsync(context, request, cancellationToken))
                {
                    return ForbidOpenIddict();
                }

                var selectorLocation = QueryHelpers.AddQueryString(
                    context.Request.PathBase + Constants.Paths.Selector,
                    new Dictionary<string, string?>
                    {
                        [@"clientId"] = request.ClientId,
                        [@"requestUri"] = request.RequestUri,
                    });
                return TypedResults.Redirect(selectorLocation);
            }

            var userId = authentication.Principal?.FindFirst(OpenIddictConstants.Claims.Subject)?.Value
                ?? authentication.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var clientId = request.ClientId;
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(clientId))
            {
                return ForbidOpenIddict();
            }

            var sessionId = $"ses_{Guid.NewGuid():N}";
            IReadOnlyList<string> authenticationMethods = ["mock_persona"];
            var principal = await ClaimsTransformation.CreateAsync(
                database,
                userId,
                sessionId,
                authenticationMethods,
                cancellationToken);
            if (principal is null)
            {
                return ForbidOpenIddict();
            }

            sessions.Create(
                sessionId,
                userId,
                clientId,
                authenticationMethods,
                "Navegador");
            principal.SetScopes(request.GetScopes());
            principal.SetResources("identity-api");
            principal.SetPresenters(clientId);

            if (!string.IsNullOrWhiteSpace(request.Nonce))
            {
                principal.SetClaim(OpenIddictConstants.Claims.Nonce, request.Nonce);
            }

            return TypedResults.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private static async Task<IResult> TokenAsync(
            HttpContext context,
            ISessionService sessions,
            CancellationToken cancellationToken)
        {
            var authentication = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            if (!authentication.Succeeded || authentication.Principal is null)
            {
                return ForbidOpenIddict();
            }

            var sessionId = authentication.Principal.FindFirst(Constants.Claims.SessionId)?.Value;
            if (string.IsNullOrWhiteSpace(sessionId) || !sessions.Touch(sessionId))
            {
                return ForbidOpenIddict();
            }

            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            if (request.IsRefreshTokenGrantType())
            {
                var previousTokenId = authentication.Principal.GetTokenId();
                if (string.IsNullOrWhiteSpace(previousTokenId)
                    || !sessions.IsRefreshTokenActive(sessionId, previousTokenId))
                {
                    return ForbidOpenIddict();
                }
            }

            return TypedResults.SignIn(
                authentication.Principal,
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private static async Task<IResult> UserInfoAsync(HttpContext context)
        {
            var authentication = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            if (!authentication.Succeeded || authentication.Principal is null)
            {
                return ForbidOpenIddict();
            }

            var principal = authentication.Principal;
            var response = new Dictionary<string, string>(StringComparer.Ordinal);
            AddClaim(principal, response, OpenIddictConstants.Claims.Subject);
            AddClaim(principal, response, OpenIddictConstants.Claims.Name);
            AddClaim(principal, response, OpenIddictConstants.Claims.Email);
            AddClaim(principal, response, OpenIddictConstants.Claims.EmailVerified);

            return TypedResults.Json(response);
        }

        private static async Task<IResult> LogoutAsync(
            HttpContext context,
            ISessionService sessions)
        {
            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            var authentication = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            if (authentication.Succeeded && authentication.Principal is not null)
            {
                var userId = authentication.Principal.FindFirst(OpenIddictConstants.Claims.Subject)?.Value;
                var sessionId = authentication.Principal.FindFirst(Constants.Claims.SessionId)?.Value;
                if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(sessionId))
                {
                    return TypedResults.BadRequest();
                }

                sessions.Revoke(userId, sessionId, Constants.Sessions.LogoutReason);
            }
            else if (!string.IsNullOrWhiteSpace(request.IdTokenHint))
            {
                return TypedResults.BadRequest();
            }

            return TypedResults.SignOut(
                authenticationSchemes:
                [
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                ]);
        }

        private static IResult ForbidOpenIddict()
        {
            return TypedResults.Forbid(authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        private static void AddClaim(ClaimsPrincipal source, IDictionary<string, string> destination, string type)
        {
            var claim = source.FindFirst(type);
            if (claim is not null)
            {
                destination[type] = claim.Value;
            }
        }
    }
}
