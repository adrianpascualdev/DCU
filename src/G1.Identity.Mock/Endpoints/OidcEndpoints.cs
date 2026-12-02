using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Models;
using G1.Identity.Mock.Persistence;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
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
        private const string BrowserIdProperty = "browser_id";
        private const string LogoutSessionIdField = "sessionId";
        private const string LogoutConfirmationIdField = "confirmationId";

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
            app.MapGet("/connect/logout", ShowLogoutConfirmationAsync)
                .WithTags("OIDC");
            app.MapPost("/connect/logout", CompleteLogoutAsync)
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

            string? browserId = null;
            authentication.Properties?.Items.TryGetValue(BrowserIdProperty, out browserId);
            sessions.Create(
                sessionId,
                userId,
                clientId,
                authenticationMethods,
                "Navegador",
                browserId);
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

        private static async Task<IResult> ShowLogoutConfirmationAsync(
            HttpContext context,
            ISessionService sessions,
            ILogoutConfirmationContextStore confirmations,
            IAntiforgery antiforgery)
        {
            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            var userId = authentication.Principal?.FindFirst(OpenIddictConstants.Claims.Subject)?.Value
                ?? authentication.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            string? browserId = null;
            authentication.Properties?.Items.TryGetValue(BrowserIdProperty, out browserId);
            if (string.IsNullOrWhiteSpace(userId)
                && string.IsNullOrWhiteSpace(request.IdTokenHint))
            {
                return TypedResults.BadRequest();
            }

            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(browserId))
            {
                return TypedResults.BadRequest();
            }

            var clientId = request.ClientId;
            var sessionsForBrowser = sessions.ListActiveForBrowser(userId, browserId)
                .Where(session => string.IsNullOrWhiteSpace(clientId)
                    || string.Equals(session.ClientId, clientId, StringComparison.Ordinal))
                .ToArray();
            if (sessionsForBrowser.Length == 0)
            {
                return TypedResults.BadRequest();
            }

            var selectedSessionId = sessionsForBrowser.Length == 1
                ? sessionsForBrowser[0].SessionId
                : context.Request.Query[LogoutSessionIdField].ToString();
            if (string.IsNullOrWhiteSpace(selectedSessionId)
                || !sessions.IsSessionOwnedByBrowser(userId, browserId, selectedSessionId))
            {
                return TypedResults.BadRequest();
            }

            var tokens = antiforgery.GetAndStoreTokens(context);
            var confirmationId = confirmations.Create(
                userId,
                browserId,
                request,
                sessionsForBrowser.Select(static session => session.SessionId).ToArray());
            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [LogoutSessionIdField] = selectedSessionId,
                [LogoutConfirmationIdField] = confirmationId,
                ["__RequestVerificationToken"] = tokens.RequestToken ?? string.Empty,
            };

            return Results.Content(BuildLogoutConfirmation(fields), Constants.ContentTypes.Html, Encoding.UTF8);
        }

        private static async Task<IResult> CompleteLogoutAsync(
            HttpContext context,
            ISessionService sessions,
            ILogoutConfirmationContextStore confirmations,
            IAntiforgery antiforgery)
        {
            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            if (context.Items[RestoreLogoutConfirmationRequestHandler.PendingConfirmationItem]
                    is not RestoreLogoutConfirmationRequestHandler.PendingLogoutConfirmation pending
                || !confirmations.TryConsume(
                    pending.ConfirmationId,
                    pending.UserId,
                    pending.BrowserId,
                    pending.SessionId,
                    out var clientId)
                || !string.Equals(clientId, pending.ClientId, StringComparison.Ordinal)
                || (clientId is not null
                    && !sessions.ListActiveForBrowser(pending.UserId, pending.BrowserId).Any(session =>
                        string.Equals(session.SessionId, pending.SessionId, StringComparison.Ordinal)
                        && string.Equals(session.ClientId, clientId, StringComparison.Ordinal)))
                || !sessions.IsSessionOwnedByBrowser(pending.UserId, pending.BrowserId, pending.SessionId))
            {
                return TypedResults.BadRequest();
            }

            if (sessions.RevokeForBrowser(
                    pending.UserId,
                    pending.BrowserId,
                    pending.SessionId,
                    Constants.Sessions.LogoutReason) != SessionMutationResult.Revoked)
            {
                return TypedResults.BadRequest();
            }

            if (string.IsNullOrWhiteSpace(request.PostLogoutRedirectUri))
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                return Results.StatusCode(StatusCodes.Status204NoContent);
            }

            return TypedResults.SignOut(
                authenticationSchemes:
                [
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                ]);
        }

        private static string BuildLogoutConfirmation(IReadOnlyDictionary<string, string> fields)
        {
            var inputs = string.Join(
                string.Empty,
                fields.Select(field => string.Concat(
                    "<input type=\"hidden\" name=\"",
                    HtmlEncoder.Default.Encode(field.Key),
                    "\" value=\"",
                    HtmlEncoder.Default.Encode(field.Value),
                    "\">")));
            return string.Concat(
                "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><title>Confirmar cierre de sesión</title></head><body><main><h1>Confirmar cierre de sesión</h1><p>Vas a cerrar la sesión seleccionada en este navegador.</p><form method=\"post\" action=\"/connect/logout\">",
                inputs,
                "<button type=\"submit\">Cerrar sesión</button></form></main></body></html>");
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
