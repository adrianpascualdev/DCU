using System.Security.Claims;
using System.Text.Json;

using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Exceptions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Routing;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Centraliza las políticas de permisos de G1 y aplica denegación por defecto.
    /// </summary>
    internal static class PermissionPolicies
    {
        private static readonly HashSet<string> KnownPermissions = new(StringComparer.Ordinal)
        {
            Constants.Permissions.UserSummaryRead,
            Constants.Permissions.UserLookup,
            Constants.Permissions.IdentityAdmin,
        };

        private const string IdentityAudience = "identity-api";
        private const string IdentityScope = "identity.api";
        private const string G3ServiceClient = "g3-service";
        private const string G4ServiceClient = "g4-service";

        /// <summary>
        /// Registra una política por cada permiso propiedad de G1.
        /// </summary>
        /// <param name="options">Opciones de autorización del host.</param>
        internal static void Configure(AuthorizationOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            foreach (var permission in KnownPermissions)
            {
                options.AddPolicy(
                    permission,
                    policy => policy
                        .RequireAuthenticatedUser()
                        .RequireAssertion(context => IsGranted(context.User, permission)));
            }

            foreach (var permission in new[] { Constants.Permissions.UserVerify, Constants.Permissions.ContactsRead })
            {
                options.AddPolicy(
                    permission,
                    policy => policy
                        .RequireAuthenticatedUser()
                        .RequireAssertion(context => IsServiceGranted(context.User, permission)));
            }

            options.AddPolicy(Constants.Policies.MeUser,
                policy => policy.RequireAuthenticatedUser()
                    .RequireAssertion(context => context.Resource is HttpContext httpContext
                        && CanAccessMe(context.User, httpContext)));
        }

        internal static bool CanAccessMe(ClaimsPrincipal principal, HttpContext context)
        {
            ArgumentNullException.ThrowIfNull(principal);
            ArgumentNullException.ThrowIfNull(context);

            return !IsServicePrincipal(principal)
                && (!IsBearerRequest(context) || HasIdentityAudience(principal));
        }

        /// <summary>
        /// Determina si una identidad posee un permiso conocido de G1.
        /// </summary>
        /// <param name="principal">Identidad autenticada que se evalúa.</param>
        /// <param name="requiredPermission">Código de permiso solicitado.</param>
        /// <returns>
        /// <see langword="true"/> solo cuando el permiso es conocido y está concedido explícitamente.
        /// </returns>
        internal static bool IsGranted(ClaimsPrincipal principal, string requiredPermission)
        {
            ArgumentNullException.ThrowIfNull(principal);

            if (!KnownPermissions.Contains(requiredPermission))
            {
                return false;
            }

            // Un servicio no puede acceder a endpoints de usuario aunque lleve un permiso heredado.
            if (IsServicePrincipal(principal))
            {
                return false;
            }

            return principal.FindAll(Constants.Claims.Permissions)
                .SelectMany(GetClaimValues)
                .Contains(requiredPermission, StringComparer.Ordinal);
        }

        /// <summary>
        /// Comprueba los permisos de los clientes de servicio de G1 sin inferirlos de roles.
        /// La autenticación del Bearer valida previamente firma, issuer y vigencia.
        /// </summary>
        internal static bool IsServiceGranted(ClaimsPrincipal principal, string requiredPermission)
        {
            ArgumentNullException.ThrowIfNull(principal);

            var clientId = principal.FindFirst(Constants.Claims.ClientId)?.Value;
            var expectedClient = requiredPermission switch
            {
                Constants.Permissions.UserVerify => G3ServiceClient,
                Constants.Permissions.ContactsRead => G4ServiceClient,
                _ => null,
            };

            if (expectedClient is null
                || !string.Equals(clientId, expectedClient, StringComparison.Ordinal)
                || !string.Equals(principal.FindFirst(Constants.Claims.Subject)?.Value, clientId, StringComparison.Ordinal)
                || principal.HasClaim(claim => claim.Type == Constants.Claims.SessionId
                    || claim.Type == Constants.Claims.Roles
                    || claim.Type == ClaimTypes.Role || claim.Type == "role"))
            {
                return false;
            }

            var audiences = principal.FindAll(Constants.Claims.Audience).SelectMany(GetClaimValues).ToArray();
            if (audiences.Length != 1 || !string.Equals(audiences[0], IdentityAudience, StringComparison.Ordinal))
            {
                return false;
            }

            var scopes = principal.FindAll(Constants.Claims.Scope)
                .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));

            var permissions = principal.FindAll(Constants.Claims.Permissions)
                .SelectMany(GetClaimValues)
                .ToArray();

            return scopes.SequenceEqual([IdentityScope], StringComparer.Ordinal)
                && permissions.SequenceEqual([requiredPermission], StringComparer.Ordinal);
        }

        private static bool IsKnownServiceClient(string? clientId) =>
            string.Equals(clientId, G3ServiceClient, StringComparison.Ordinal)
            || string.Equals(clientId, G4ServiceClient, StringComparison.Ordinal);

        private static bool IsServicePrincipal(ClaimsPrincipal principal)
        {
            var clientId = principal.FindFirst(Constants.Claims.ClientId)?.Value;
            return IsKnownServiceClient(clientId)
                || (!string.IsNullOrEmpty(clientId)
                    && string.Equals(principal.FindFirst(Constants.Claims.Subject)?.Value, clientId, StringComparison.Ordinal)
                    && !principal.HasClaim(claim => claim.Type == Constants.Claims.SessionId));
        }

        private static bool IsBearerRequest(HttpContext context) =>
            context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

        private static bool HasIdentityAudience(ClaimsPrincipal principal)
        {
            var audiences = principal.FindAll(Constants.Claims.Audience).SelectMany(GetClaimValues).ToArray();
            return audiences.Length == 1 && string.Equals(audiences[0], IdentityAudience, StringComparison.Ordinal);
        }

        /// <summary>
        /// Crea el adaptador que traduce los rechazos de autorización al contrato de errores de G1.
        /// </summary>
        /// <returns>Manejador de resultados de autorización.</returns>
        internal static IAuthorizationMiddlewareResultHandler CreateResultHandler(IAuditService? auditService = null)
        {
            return new ProblemDetailsAuthorizationResultHandler(auditService);
        }

        /// <summary>
        /// Registra el traductor de rechazos de autorización en el contenedor.
        /// </summary>
        /// <param name="services">Colección de servicios del host.</param>
        internal static void RegisterResultHandler(IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddSingleton<IAuthorizationMiddlewareResultHandler>(
                provider => CreateResultHandler(provider.GetService<IAuditService>()));
        }

        private sealed class ProblemDetailsAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
        {
            private readonly IAuditService? _auditService;

            internal ProblemDetailsAuthorizationResultHandler(IAuditService? auditService)
            {
                _auditService = auditService;
            }

            public Task HandleAsync(
                RequestDelegate next,
                HttpContext context,
                AuthorizationPolicy policy,
                PolicyAuthorizationResult authorizeResult)
            {
                if (authorizeResult.Succeeded)
                {
                    return next(context);
                }

                if (authorizeResult.Forbidden && _auditService is not null)
                {
                    var actorUserId = context.User.FindFirst(Constants.Claims.Subject)?.Value;
                    if (!string.IsNullOrWhiteSpace(actorUserId))
                    {
                        var target = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText
                            ?? @"authorization";
                        _auditService.Record(
                            @"access_denied", actorUserId, target, @"denied",
                            ProblemResponseWriter.GetTraceId(context));
                    }
                }

                var authenticationFailure = context.Features
                    .Get<IAuthenticateResultFeature>()?
                    .AuthenticateResult?
                    .Failure;
                var credentialsProvided = !string.IsNullOrWhiteSpace(context.Request.Headers.Authorization)
                    || context.Request.Cookies.ContainsKey(Constants.Antiforgery.SessionCookieName);
                var errorCode = authorizeResult.Forbidden
                    ? Constants.ErrorCodes.PermissionDenied
                    : authenticationFailure is not null || credentialsProvided
                        ? Constants.ErrorCodes.SessionInvalid
                        : Constants.ErrorCodes.SessionRequired;

                context.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
                if (IsIntegrationEndpoint(context.GetEndpoint()))
                {
                    if (authorizeResult.Forbidden
                        && (!IsServicePrincipal(context.User) || HasIdentityAudience(context.User)))
                    {
                        return ProblemResponseWriter.WriteAsync(context, StatusCodes.Status403Forbidden,
                            Constants.ErrorCodes.IntegrationForbidden, context.RequestAborted);
                    }

                    context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
                    return ProblemResponseWriter.WriteAsync(context, StatusCodes.Status401Unauthorized,
                        Constants.ErrorCodes.IntegrationUnauthenticated, context.RequestAborted);
                }

                if (IsMeEndpoint(context.GetEndpoint()) && authorizeResult.Forbidden)
                {
                    if (IsBearerRequest(context) && !HasIdentityAudience(context.User))
                    {
                        context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
                        return ErrorMapping.WriteProblemAsync(context, Constants.ErrorCodes.SessionInvalid,
                            context.RequestAborted);
                    }

                    return ErrorMapping.WriteProblemAsync(context, Constants.ErrorCodes.PermissionDenied,
                        context.RequestAborted);
                }

                return ErrorMapping.WriteProblemAsync(context, errorCode, context.RequestAborted);
            }

            private static bool IsIntegrationEndpoint(Endpoint? endpoint)
            {
                var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText?.TrimStart('/');
                return route is not null && (
                    route.Equals("api/v1/identity/users/{userId}/verification", StringComparison.OrdinalIgnoreCase)
                    || route.Equals("api/v1/identity/me/delegations/{subjectUserId}", StringComparison.OrdinalIgnoreCase)
                    || route.Equals("api/v1/identity/contacts/lookup", StringComparison.OrdinalIgnoreCase));
            }

            private static bool IsMeEndpoint(Endpoint? endpoint) =>
                string.Equals((endpoint as RouteEndpoint)?.RoutePattern.RawText?.TrimStart('/'),
                    "api/v1/identity/me", StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> GetClaimValues(Claim claim)
        {
            if (!claim.Value.StartsWith(@"[", StringComparison.Ordinal))
            {
                return new[] { claim.Value };
            }

            try
            {
                return JsonSerializer.Deserialize<string[]>(claim.Value) ?? Array.Empty<string>();
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
        }
    }
}
