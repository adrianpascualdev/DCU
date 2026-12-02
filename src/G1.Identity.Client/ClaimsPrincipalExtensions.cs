using System.Security.Claims;

namespace G1.Identity.Client;

/// <summary>
/// Lectura de los claims de G1 desde el usuario autenticado de la petición.
/// </summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>Obtiene el <c>userId</c> opaco de G1 (claim <c>sub</c>).</summary>
    /// <param name="principal">Usuario de la petición.</param>
    /// <returns>El identificador, o <see langword="null"/> si no está autenticado con G1.</returns>
    public static string? GetG1UserId(this ClaimsPrincipal principal) => principal.FindFirst(G1ClaimTypes.Subject)?.Value;

    /// <summary>Obtiene el <c>sessionId</c> de G1 (claim <c>sid</c>).</summary>
    /// <param name="principal">Usuario de la petición.</param>
    /// <returns>El identificador de sesión, o <see langword="null"/>.</returns>
    public static string? GetG1SessionId(this ClaimsPrincipal principal) => principal.FindFirst(G1ClaimTypes.SessionId)?.Value;

    /// <summary>Obtiene los códigos de rol del token.</summary>
    /// <param name="principal">Usuario de la petición.</param>
    /// <returns>Los códigos de rol.</returns>
    public static IReadOnlyList<string> GetG1Roles(this ClaimsPrincipal principal) =>
        principal.FindAll(G1ClaimTypes.Roles).Select(claim => claim.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Obtiene los códigos de permiso del token.</summary>
    /// <param name="principal">Usuario de la petición.</param>
    /// <returns>Los códigos de permiso.</returns>
    public static IReadOnlyList<string> GetG1Permissions(this ClaimsPrincipal principal) =>
        principal.FindAll(G1ClaimTypes.Permissions).Select(claim => claim.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Indica si el token concede el permiso. Los códigos desconocidos se tratan como no concedidos.</summary>
    /// <param name="principal">Usuario de la petición.</param>
    /// <param name="permission">Código de permiso.</param>
    /// <returns><see langword="true"/> si el permiso está concedido.</returns>
    public static bool HasG1Permission(this ClaimsPrincipal principal, string permission) =>
        principal.HasClaim(claim => claim.Type == G1ClaimTypes.Permissions && string.Equals(claim.Value, permission, StringComparison.Ordinal));

    /// <summary>Indica si el token incluye el rol.</summary>
    /// <param name="principal">Usuario de la petición.</param>
    /// <param name="role">Código de rol (ver <see cref="G1Roles"/>).</param>
    /// <returns><see langword="true"/> si el rol está asignado.</returns>
    public static bool HasG1Role(this ClaimsPrincipal principal, string role) =>
        principal.HasClaim(claim => claim.Type == G1ClaimTypes.Roles && string.Equals(claim.Value, role, StringComparison.Ordinal));
}
