using System.Security.Claims;
using System.Collections.Immutable;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Construye la fotografía de claims de una persona que OpenIddict firma al emitir tokens.
    /// </summary>
    internal static class ClaimsTransformation
    {
        /// <summary>
        /// Crea una identidad OIDC a partir de la persona persistida y sus asignaciones vigentes.
        /// </summary>
        /// <param name="context">Contexto de persistencia de identidad.</param>
        /// <param name="userId">Identificador opaco de la persona.</param>
        /// <param name="sessionId">Identificador de la sesión creada para la autorización.</param>
        /// <param name="authenticationMethods">Métodos de autenticación de la sesión.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Principal OIDC con los claims contractuales.</returns>
        internal static async Task<ClaimsPrincipal?> CreateAsync(
            G1IdentityDbContext context,
            string userId,
            string sessionId,
            IReadOnlyList<string> authenticationMethods,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
            ArgumentNullException.ThrowIfNull(authenticationMethods);

            var persona = await context.MockPersonas
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.UserId == userId, cancellationToken);
            if (persona is null || !persona.CanAuthorize())
            {
                return null;
            }

            var roles = await context.RoleAssignments
                .AsNoTracking()
                .Where(assignment => assignment.UserId == userId && assignment.RevokedAt == null)
                .Select(assignment => assignment.RoleCode)
                .OrderBy(code => code)
                .ToArrayAsync(cancellationToken);

            var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            identity.SetClaim(OpenIddictConstants.Claims.Subject, persona.UserId);
            identity.SetClaim(OpenIddictConstants.Claims.Name, persona.DisplayName);
            identity.SetClaim(OpenIddictConstants.Claims.Email, persona.Email);
            identity.SetClaim(OpenIddictConstants.Claims.EmailVerified, persona.EmailVerified.ToString().ToLowerInvariant());
            identity.SetClaim("phone_verified", persona.PhoneVerified.ToString().ToLowerInvariant());
            identity.SetClaim(Constants.Claims.SessionId, sessionId);
            identity.AddClaim(new Claim(
                OpenIddictConstants.Claims.AuthenticationTime,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
                ClaimValueTypes.Integer64));
            identity.SetClaims(OpenIddictConstants.Claims.Role, roles.ToImmutableArray());
            identity.SetClaims(OpenIddictConstants.Claims.AuthenticationMethodReference, authenticationMethods.ToImmutableArray());

            var principal = new ClaimsPrincipal(identity);
            principal.SetDestinations(static claim => claim.Type switch
            {
                OpenIddictConstants.Claims.Nonce
                    => [OpenIddictConstants.Destinations.IdentityToken],
                OpenIddictConstants.Claims.AuthenticationTime
                    => [OpenIddictConstants.Destinations.IdentityToken],
                OpenIddictConstants.Claims.Name or OpenIddictConstants.Claims.Email or OpenIddictConstants.Claims.EmailVerified
                    => [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],
                Constants.Claims.SessionId
                    => [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],
                OpenIddictConstants.Claims.Role or Constants.Claims.Permissions or "phone_verified"
                    => [OpenIddictConstants.Destinations.AccessToken],
                OpenIddictConstants.Claims.AuthenticationMethodReference
                    => [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],
                _ => [OpenIddictConstants.Destinations.AccessToken],
            });

            return principal;
        }

        /// <summary>
        /// Comprueba si el principal tiene concedido el scope indicado.
        /// Admite tanto los scopes internos de OpenIddict como el claim
        /// <c>scope</c> presente en los access tokens ya validados.
        /// </summary>
        /// <param name="principal">Principal OIDC.</param>
        /// <param name="scope">Scope que se desea comprobar.</param>
        /// <returns><see langword="true"/> cuando el scope está concedido.</returns>
        internal static bool HasGrantedScope(ClaimsPrincipal principal, string scope)
        {
            ArgumentNullException.ThrowIfNull(principal);
            ArgumentException.ThrowIfNullOrWhiteSpace(scope);

            return principal.HasScope(scope)
                || principal.FindAll(Constants.Claims.Scope)
                    .SelectMany(static claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Contains(scope, StringComparer.Ordinal);
        }

        /// <summary>
        /// Retira los claims de correo cuando el scope <c>email</c> no está concedido.
        /// La decisión se toma sobre los scopes efectivamente concedidos al principal.
        /// </summary>
        /// <param name="principal">Principal OIDC que se va a emitir o validar.</param>
        internal static void FilterClaimsByGrantedScopes(ClaimsPrincipal principal)
        {
            ArgumentNullException.ThrowIfNull(principal);
            if (HasGrantedScope(principal, OpenIddictConstants.Scopes.Email))
            {
                return;
            }

            foreach (var identity in principal.Identities)
            {
                var restrictedClaims = identity.Claims
                    .Where(static claim =>
                        string.Equals(claim.Type, OpenIddictConstants.Claims.Email, StringComparison.Ordinal)
                        || string.Equals(claim.Type, OpenIddictConstants.Claims.EmailVerified, StringComparison.Ordinal))
                    .ToArray();
                foreach (var claim in restrictedClaims)
                {
                    identity.RemoveClaim(claim);
                }
            }
        }

        /// <summary>
        /// Sustituye la fotografía de permisos al canjear un código o renovar un token de usuario.
        /// Solo el recurso de identidad puede recibir permisos internos del catálogo G1.
        /// </summary>
        internal static async Task RefreshUserPermissionsAsync(
            ClaimsPrincipal principal,
            G1IdentityDbContext database,
            IUserPermissionAssignmentService assignments,
            CancellationToken cancellationToken)
        {
            var permissions = ImmutableArray<string>.Empty;
            var userId = principal.GetClaim(OpenIddictConstants.Claims.Subject);
            var resources = principal.GetResources();
            if (!string.IsNullOrWhiteSpace(userId) && resources.Length == 1
                && string.Equals(resources[0], IntegrationClients.IdentityApiAudience, StringComparison.Ordinal))
            {
                var active = await assignments.GetActivePermissionsAsync(userId, cancellationToken);
                if (active.Count > 0)
                {
                    var catalog = await database.Permissions.AsNoTracking()
                        .Where(permission => permission.OwnerModule == Constants.Catalog.OwnerModule
                            && permission.Code != Constants.Permissions.UserVerify
                            && permission.Code != Constants.Permissions.ContactsRead)
                        .Select(permission => permission.Code)
                        .ToArrayAsync(cancellationToken);
                    permissions = active.Intersect(catalog, StringComparer.Ordinal).ToImmutableArray();
                }
            }

            principal.SetClaims(Constants.Claims.Permissions, permissions);
            foreach (var claim in principal.FindAll(Constants.Claims.Permissions))
            {
                claim.SetDestinations(OpenIddictConstants.Destinations.AccessToken);
            }
        }
    }
}
