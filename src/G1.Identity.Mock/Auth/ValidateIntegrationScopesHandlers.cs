using G1.Identity.Mock.Fixtures;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Rechaza con <c>invalid_scope</c> que un cliente web intergrupal solicite
    /// <c>offline_access</c>, antes de que OpenIddict lo rechace con el código
    /// genérico de permisos de scope.
    /// </summary>
    internal sealed class RejectIntegrationWebOfflineAccessHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
    {
        /// <inheritdoc />
        public ValueTask HandleAsync(
            OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
        {
            if (context.IsRejected
                || !IntegrationClients.IsAgreementWebClient(context.Request.ClientId)
                || !context.Request.GetScopes().Contains(
                    OpenIddictConstants.Scopes.OfflineAccess,
                    StringComparer.Ordinal))
            {
                return default;
            }

            context.Reject(
                OpenIddictConstants.Errors.InvalidScope,
                "Los clientes web intergrupales no pueden solicitar refresh tokens.",
                null);
            return default;
        }
    }

    /// <summary>
    /// Rechaza peticiones de autorización de clientes intergrupales sin exactamente
    /// una API autorizada, con varias APIs o con refresh tokens.
    /// </summary>
    internal sealed class ValidateIntegrationAuthorizationScopesHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
    {
        /// <inheritdoc />
        public ValueTask HandleAsync(
            OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
        {
            if (context.IsRejected
                || !IntegrationClients.IsAgreementWebClient(context.Request.ClientId)
                || !TryGetScopeError(
                    context.Request.ClientId,
                    context.Request.GetScopes(),
                    out var error,
                    out var description))
            {
                return default;
            }

            context.Reject(error, description, null);
            return default;
        }

        private static bool TryGetScopeError(
            string? clientId,
            IEnumerable<string> scopes,
            out string error,
            out string description)
        {
            error = OpenIddictConstants.Errors.InvalidScope;
            if (scopes.Any(static scope => string.Equals(
                    scope,
                    OpenIddictConstants.Scopes.OfflineAccess,
                    StringComparison.Ordinal)))
            {
                description = "Los clientes web intergrupales no pueden solicitar refresh tokens.";
                return true;
            }

            var apiScopes = scopes
                .Where(IntegrationClients.IsApiScope)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (apiScopes.Length == 0)
            {
                description = "Cada access token debe solicitar exactamente una API intergrupal.";
                return true;
            }

            if (apiScopes.Length > 1)
            {
                error = OpenIddictConstants.Errors.InvalidRequest;
                description = "Cada access token solo puede solicitar una API intergrupal.";
                return true;
            }

            if (apiScopes.Any(scope => !IntegrationClients.IsAllowedWebApiScope(clientId, scope)))
            {
                description = "El cliente no está autorizado a solicitar uno de los scopes de API indicados.";
                return true;
            }

            description = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Impide que una petición de token de un cliente intergrupal añada
    /// scopes de API distintos de los autorizados o solicite refresh tokens.
    /// </summary>
    internal sealed class ValidateIntegrationTokenScopesHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenRequestContext>
    {
        /// <inheritdoc />
        public ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenRequestContext context)
        {
            if (context.IsRejected)
            {
                return default;
            }

            if (context.Request.IsClientCredentialsGrantType())
            {
                if (!IntegrationClients.IsServiceClient(context.Request.ClientId))
                {
                    context.Reject(
                        OpenIddictConstants.Errors.UnauthorizedClient,
                        "El cliente no puede solicitar tokens de servicio.",
                        null);
                    return default;
                }

                var requestedScopes = context.Request.GetScopes();
                var serviceApiScopes = requestedScopes
                    .Where(IntegrationClients.IsApiScope)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (serviceApiScopes.Length > 1)
                {
                    context.Reject(
                        OpenIddictConstants.Errors.InvalidRequest,
                        "Cada access token solo puede solicitar una API intergrupal.",
                        null);
                    return default;
                }

                if (!IntegrationClients.TryResolveServiceAccess(
                        context.Request.ClientId,
                        requestedScopes,
                        out _,
                        out _))
                {
                    context.Reject(
                        OpenIddictConstants.Errors.InvalidScope,
                        "El cliente de servicio no está autorizado para el scope solicitado.",
                        null);
                }

                return default;
            }

            if (!IntegrationClients.IsAgreementWebClient(context.Request.ClientId))
            {
                return default;
            }

            var scopes = context.Request.GetScopes();
            if (scopes.Any(static scope => string.Equals(
                    scope,
                    OpenIddictConstants.Scopes.OfflineAccess,
                    StringComparison.Ordinal)))
            {
                context.Reject(
                    OpenIddictConstants.Errors.InvalidScope,
                    "Los clientes web intergrupales no pueden solicitar refresh tokens.",
                    null);
                return default;
            }

            var apiScopes = scopes
                .Where(IntegrationClients.IsApiScope)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (apiScopes.Length > 1)
            {
                context.Reject(
                    OpenIddictConstants.Errors.InvalidRequest,
                    "Cada access token solo puede solicitar una API intergrupal.",
                    null);
                return default;
            }

            if (apiScopes.Any(scope => !IntegrationClients.IsAllowedWebApiScope(
                    context.Request.ClientId,
                    scope)))
            {
                context.Reject(
                    OpenIddictConstants.Errors.InvalidScope,
                    "El cliente no está autorizado a solicitar uno de los scopes de API indicados.",
                    null);
            }

            return default;
        }
    }
}
