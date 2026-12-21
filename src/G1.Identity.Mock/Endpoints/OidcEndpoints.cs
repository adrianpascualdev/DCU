using System.Collections.Immutable;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Accounts;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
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
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (!authentication.Succeeded || RequiresNewLogin(request, authentication.Properties))
            {
                if (!await binder.BindContextAsync(context, request, cancellationToken))
                {
                    return ForbidOpenIddict();
                }

                var loginPath = context.RequestServices.GetRequiredService<IConfiguration>().GetLocalAccounts().Enabled
                    ? AccountEndpoints.LoginPath
                    : Constants.Paths.Selector;
                var selectorLocation = QueryHelpers.AddQueryString(
                    context.Request.PathBase + loginPath,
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
            IReadOnlyList<string> authenticationMethods =
            [
                authentication.Principal?.FindFirst(LocalAccountService.AuthenticationMethodClaim)?.Value ?? "mock_persona",
            ];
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
            var session = sessions.Create(
                sessionId,
                userId,
                clientId,
                authenticationMethods,
                "Navegador",
                browserId);
            principal.SetScopes(request.GetScopes());
            ClaimsTransformation.ApplyScopeClaims(principal);
            if (IntegrationClients.IsAgreementWebClient(clientId))
            {
                if (!IntegrationClients.TryResolveAudience(clientId, request.GetScopes(), out var audience))
                {
                    return ForbidOpenIddict();
                }

                if (!string.IsNullOrWhiteSpace(audience))
                {
                    principal.SetResources(audience);
                }
            }
            else
            {
                principal.SetResources(IntegrationClients.IdentityApiAudience);
            }

            principal.SetPresenters(clientId);

            if (!string.IsNullOrWhiteSpace(request.Nonce))
            {
                principal.SetClaim(OpenIddictConstants.Claims.Nonce, request.Nonce);
            }

            // Cookie dedicada de la API: independiente de la cookie SSO y ligada al sid
            // de la sesión ya validada. Se emite solo cuando la autorización va a completarse.
            await SessionCookieAuthentication.SignInAsync(context, session).ConfigureAwait(false);

            return TypedResults.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        /// <summary>
        /// Indica si la aplicación pide elegir usuario (<c>prompt=login</c> o <c>select_account</c>) y aún no se ha hecho
        /// para esta misma solicitud. La marca viaja cifrada en la cookie SSO y evita repetir el selector al volver de él.
        /// </summary>
        private static bool RequiresNewLogin(OpenIddictRequest request, AuthenticationProperties? properties)
        {
            if (!request.HasPromptValue(OpenIddictConstants.PromptValues.Login)
                && !request.HasPromptValue(OpenIddictConstants.PromptValues.SelectAccount))
            {
                return false;
            }

            string? loginRequest = null;
            properties?.Items.TryGetValue(SelectorEndpointDefinition.LoginRequestProperty, out loginRequest);
            return string.IsNullOrEmpty(loginRequest)
                || !string.Equals(loginRequest, request.RequestUri, StringComparison.Ordinal);
        }

        private static async Task<IResult> TokenAsync(
            HttpContext context,
            ISessionService sessions,
            G1IdentityDbContext database,
            IUserPermissionAssignmentService assignments,
            CancellationToken cancellationToken)
        {
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
            var request = context.GetOpenIddictServerRequest();
            if (request is null)
            {
                return ForbidOpenIddict();
            }

            if (request.IsClientCredentialsGrantType())
            {
                return IssueServiceAccessToken(request);
            }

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

            if (request.IsRefreshTokenGrantType())
            {
                var previousTokenId = authentication.Principal.GetTokenId();
                if (string.IsNullOrWhiteSpace(previousTokenId)
                    || !sessions.IsRefreshTokenActive(sessionId, previousTokenId))
                {
                    return ForbidOpenIddict();
                }
            }

            await ClaimsTransformation.RefreshUserPermissionsAsync(
                authentication.Principal, database, assignments, cancellationToken);
            ClaimsTransformation.ApplyScopeClaims(authentication.Principal);

            return TypedResults.SignIn(
                authentication.Principal,
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private static IResult IssueServiceAccessToken(OpenIddictRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.ClientId)
                || !IntegrationClients.TryResolveServiceAccess(
                    request.ClientId,
                    request.GetScopes(),
                    out var audience,
                    out var permissions))
            {
                return ForbidOpenIddict();
            }

            var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            identity.SetClaim(OpenIddictConstants.Claims.Subject, request.ClientId);
            identity.SetClaim(OpenIddictConstants.Claims.ClientId, request.ClientId);
            identity.SetScopes(request.GetScopes());
            identity.SetClaims(Constants.Claims.Permissions, permissions.ToImmutableArray());

            var principal = new ClaimsPrincipal(identity);
            principal.SetResources(audience!);
            principal.SetDestinations(static _ => [OpenIddictConstants.Destinations.AccessToken]);

            return TypedResults.SignIn(
                principal,
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private static async Task<IResult> UserInfoAsync(HttpContext context)
        {
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
            var authentication = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            if (!authentication.Succeeded || authentication.Principal is null)
            {
                return ForbidOpenIddict();
            }

            var principal = authentication.Principal;
            var response = new Dictionary<string, object>(StringComparer.Ordinal);
            AddClaim(principal, response, OpenIddictConstants.Claims.Subject);
            AddClaim(principal, response, OpenIddictConstants.Claims.Name);
            if (ClaimsTransformation.HasEmailScope(principal))
            {
                AddClaim(principal, response, OpenIddictConstants.Claims.Email);
                AddBooleanClaim(principal, response, OpenIddictConstants.Claims.EmailVerified);
            }

            return TypedResults.Json(response);
        }

        private static async Task<IResult> ShowLogoutConfirmationAsync(
            HttpContext context,
            ISessionService sessions,
            ILogoutConfirmationContextStore confirmations,
            IAntiforgery antiforgery)
        {
            context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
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

            var hint = context.Items[RestoreLogoutConfirmationRequestHandler.ValidatedHintSubjectItem]
                as RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint;
            var hintSubject = hint?.Subject;
            if (string.IsNullOrWhiteSpace(userId))
            {
                userId = hintSubject;
            }
            else if (!string.IsNullOrWhiteSpace(hintSubject)
                && !string.Equals(userId, hintSubject, StringComparison.Ordinal))
            {
                return TypedResults.BadRequest();
            }

            if (string.IsNullOrWhiteSpace(userId))
            {
                return TypedResults.BadRequest();
            }

            var clientId = request.ClientId ?? hint?.ClientId;
            if (hint is not null && !string.Equals(clientId, hint.ClientId, StringComparison.Ordinal))
            {
                return TypedResults.BadRequest();
            }
            var sessionsForBrowser = string.IsNullOrWhiteSpace(browserId)
                ? sessions.ListActive(userId)
                : sessions.ListActiveForBrowser(userId, browserId);
            sessionsForBrowser = sessionsForBrowser
                .Where(session => string.IsNullOrWhiteSpace(clientId)
                    || string.Equals(session.ClientId, clientId, StringComparison.Ordinal))
                .ToArray();
            if (sessionsForBrowser.Count == 0)
            {
                return TypedResults.BadRequest();
            }

            if (!string.IsNullOrWhiteSpace(request.IdTokenHint) && hint is null)
            {
                return TypedResults.BadRequest();
            }

            if (authentication.Succeeded && string.IsNullOrWhiteSpace(browserId))
            {
                return TypedResults.BadRequest();
            }

            if (hint is null && string.IsNullOrWhiteSpace(browserId))
            {
                return TypedResults.BadRequest();
            }

            if (hint is not null)
            {
                sessionsForBrowser = sessionsForBrowser
                    .Where(session =>
                        string.Equals(session.SessionId, hint.SessionId, StringComparison.Ordinal)
                        && string.Equals(session.ClientId, hint.ClientId, StringComparison.Ordinal))
                    .ToArray();
            }

            if (sessionsForBrowser.Count == 0)
            {
                return TypedResults.BadRequest();
            }

            var eligibleSessionIds = sessionsForBrowser
                .Select(static session => session.SessionId)
                .ToArray();
            var tokens = antiforgery.GetAndStoreTokens(context);
            var confirmationId = confirmations.Create(
                userId,
                browserId,
                CreateLogoutRequest(request, clientId),
                sessionsForBrowser.Select(static session => session.SessionId).ToArray(),
                hint,
                context);
            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [LogoutConfirmationIdField] = confirmationId,
                ["__RequestVerificationToken"] = tokens.RequestToken ?? string.Empty,
            };

            if (eligibleSessionIds.Length == 1)
            {
                fields[LogoutSessionIdField] = eligibleSessionIds[0];
            }

            return Results.Content(BuildLogoutConfirmation(fields, eligibleSessionIds), Constants.ContentTypes.Html, Encoding.UTF8);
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
        is not RestoreLogoutConfirmationRequestHandler.PendingLogoutConfirmation pending)
            {
                return TypedResults.BadRequest();
            }

            var currentHint =
                context.Items[RestoreLogoutConfirmationRequestHandler.ValidatedHintSubjectItem]
                    as RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint;

            if (!string.IsNullOrWhiteSpace(request.IdTokenHint)
                && currentHint is null)
            {
                return TypedResults.BadRequest();
            }

            if (string.IsNullOrWhiteSpace(pending.UserId))
            {
                if (currentHint is null || pending.BrowserId is not null)
                {
                    return TypedResults.BadRequest();
                }

                pending = pending with { UserId = currentHint.Subject };
            }

            if (currentHint is not null
                && (!string.Equals(pending.UserId, currentHint.Subject, StringComparison.Ordinal)
                    || !string.Equals(pending.SessionId, currentHint.SessionId, StringComparison.Ordinal)
                    || !string.Equals(pending.ClientId, currentHint.ClientId, StringComparison.Ordinal)))
            {
                return TypedResults.BadRequest();
            }

            if (!confirmations.TryConsume(
                                pending.ConfirmationId,
                                pending.UserId,
                                pending.BrowserId,
                                pending.SessionId,
                                context,
                                out var clientId,
                                out var validatedHint)
                            || !string.Equals(clientId, pending.ClientId, StringComparison.Ordinal)
                            || (pending.BrowserId is not null && clientId is not null
                                && !sessions.ListActiveForBrowser(pending.UserId, pending.BrowserId).Any(session =>
                                    string.Equals(session.SessionId, pending.SessionId, StringComparison.Ordinal)
                                    && string.Equals(session.ClientId, clientId, StringComparison.Ordinal)))
                            || (pending.BrowserId is not null && !sessions.IsSessionOwnedByBrowser(pending.UserId, pending.BrowserId, pending.SessionId)))
            {
                return TypedResults.BadRequest();
            }

            if (string.IsNullOrWhiteSpace(pending.BrowserId)
                && (validatedHint is null
                    || !string.Equals(validatedHint.Subject, pending.UserId, StringComparison.Ordinal)
                    || !string.Equals(validatedHint.SessionId, pending.SessionId, StringComparison.Ordinal)
                    || !string.Equals(validatedHint.ClientId, clientId, StringComparison.Ordinal)
                    || !sessions.ListActive(pending.UserId).Any(session =>
                        string.Equals(session.SessionId, validatedHint.SessionId, StringComparison.Ordinal)
                        && string.Equals(session.ClientId, validatedHint.ClientId, StringComparison.Ordinal))))
            {
                return TypedResults.BadRequest();
            }

            var revoked = string.IsNullOrWhiteSpace(pending.BrowserId)
                ? sessions.Revoke(pending.UserId, pending.SessionId, Constants.Sessions.LogoutReason)
                : sessions.RevokeForBrowser(
                    pending.UserId,
                    pending.BrowserId,
                    pending.SessionId,
                    Constants.Sessions.LogoutReason);
            if (revoked != SessionMutationResult.Revoked)
            {
                return TypedResults.BadRequest();
            }

            var closeBrowser = !string.IsNullOrWhiteSpace(pending.BrowserId)
                && sessions.ListActiveForBrowser(pending.UserId, pending.BrowserId).Count == 0;
            // La cookie dedicada solo se limpia si su propia sesión ya no está activa.
            // Cerrar la sesión SSO de A no debe borrar una cookie dedicada activa de B.
            await SessionCookieAuthentication.SignOutIfInactiveAsync(context).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(request.PostLogoutRedirectUri))
            {
                await context.SignOutAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ConfigureAwait(false);
                if (closeBrowser)
                {
                    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                }

                return Results.StatusCode(StatusCodes.Status204NoContent);
            }

            return closeBrowser
                ? TypedResults.SignOut(
                    authenticationSchemes:
                    [
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                    ])
                : TypedResults.SignOut(
                    authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        private static string BuildLogoutConfirmation(IReadOnlyDictionary<string, string> fields, IReadOnlyList<string> sessionIds)
        {
            var inputs = string.Join(
                string.Empty,
                fields.Select(field => string.Concat(
                    "<input type=\"hidden\" name=\"",
                    HtmlEncoder.Default.Encode(field.Key),
                    "\" value=\"",
                    HtmlEncoder.Default.Encode(field.Value),
                    "\">")));
            var selection = sessionIds.Count > 1
                ? string.Concat("<label for=\"sessionId\">Sesión a cerrar</label><select id=\"sessionId\" name=\"sessionId\">", string.Join(string.Empty, sessionIds.Select(sessionId => string.Concat("<option value=\"", HtmlEncoder.Default.Encode(sessionId), "\">", HtmlEncoder.Default.Encode(sessionId), "</option>"))), "</select>")
                : string.Empty;
            return string.Concat(
                "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><title>Confirmar cierre de sesión</title></head><body><main><h1>Confirmar cierre de sesión</h1><p>Vas a cerrar la sesión seleccionada en este navegador.</p><form method=\"post\" action=\"/connect/logout\">",
                inputs, selection,
                "<button type=\"submit\">Cerrar sesión</button></form></main></body></html>");
        }

        private static OpenIddictRequest CreateLogoutRequest(OpenIddictRequest request, string? clientId)
        {
            var parameters = new Dictionary<string, OpenIddictParameter>(request.GetParameters(), StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(clientId) && string.IsNullOrWhiteSpace(request.ClientId))
            {
                parameters[OpenIddictConstants.Parameters.ClientId] = clientId;
            }

            return new OpenIddictRequest(parameters);
        }

        private static IResult ForbidOpenIddict()
        {
            return TypedResults.Forbid(authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        private static void AddClaim(ClaimsPrincipal source, IDictionary<string, object> destination, string type)
        {
            var claim = source.FindFirst(type);
            if (claim is not null)
            {
                destination[type] = claim.Value;
            }
        }

        private static void AddBooleanClaim(ClaimsPrincipal source, IDictionary<string, object> destination, string type)
        {
            var claim = source.FindFirst(type);
            if (claim is not null && bool.TryParse(claim.Value, out var value))
            {
                destination[type] = value;
            }
        }
    }
}
