using System.Security.Claims;
using System.Text.Json;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Publica <c>roles</c> como lista JSON en los tokens de persona, según el contrato 2.0.0.
    /// El claim <c>role</c> del access token se conserva por compatibilidad.
    /// </summary>
    /// <remarks>
    /// Se aplica sobre los principales ya preparados: un claim con un único valor se serializaría como texto,
    /// y una lista guardada en el código o en el refresh token se leería como valores sueltos.
    /// </remarks>
    internal sealed class RolesClaimHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        private const string JsonArrayValueType = "JSON_ARRAY";

        public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            // Los tokens de servicio no representan a una persona: no llevan sid ni roles.
            if (context.Principal is null
                || string.IsNullOrWhiteSpace(context.Principal.GetClaim(Constants.Claims.SessionId)))
            {
                return default;
            }

            var roles = JsonSerializer.Serialize(context.Principal.GetClaims(OpenIddictConstants.Claims.Role));
            SetRoles(context.AccessTokenPrincipal, roles);

            if (context.Principal.HasScope(OpenIddictConstants.Scopes.Profile))
            {
                SetRoles(context.IdentityTokenPrincipal, roles);
            }

            return default;
        }

        private static void SetRoles(ClaimsPrincipal? principal, string roles)
        {
            if (principal?.Identity is ClaimsIdentity identity)
            {
                identity.RemoveClaims(Constants.Claims.Roles);
                identity.AddClaim(new Claim(Constants.Claims.Roles, roles, JsonArrayValueType));
            }
        }
    }
}
