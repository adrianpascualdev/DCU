using G1.Identity.Client.Models;

namespace G1.Identity.Client;

/// <summary>
/// Cliente tipado de la API de identidad de G1 (<c>/api/v1/identity</c>).
/// </summary>
/// <remarks>
/// Cada llamada se hace en nombre del usuario cuyo access token adjunta el <see cref="HttpClient"/>
/// (por ejemplo, con <see cref="G1IdentityClientBuilderExtensions.ForwardCurrentUserAccessToken"/>).
/// Los errores de la API se lanzan como <see cref="G1IdentityApiException"/>.
/// </remarks>
public interface IG1IdentityClient
{
    /// <summary>Obtiene la identidad, roles y permisos efectivos del usuario autenticado.</summary>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>La identidad del usuario.</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida (401) u otro error de la API.</exception>
    Task<MeResponse> GetCurrentIdentityAsync(CancellationToken cancellationToken = default);

    /// <summary>Obtiene el resumen mínimo de otro usuario. Requiere <see cref="G1Permissions.UsersSummaryRead"/>.</summary>
    /// <param name="userId">Identificador opaco del usuario.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El resumen, o <see langword="null"/> si el usuario no existe o no es visible (404).</returns>
    /// <exception cref="G1IdentityApiException">Permiso insuficiente (403), credencial inválida (401) u otro error.</exception>
    Task<UserSummary?> GetUserSummaryAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resuelve usuarios por lote. Requiere <see cref="G1Permissions.UsersLookup"/>. Deduplica y divide
    /// automáticamente en peticiones de 100 identificadores como máximo.
    /// </summary>
    /// <param name="userIds">Identificadores a resolver.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Usuarios encontrados y ausentes.</returns>
    /// <exception cref="G1IdentityApiException">Petición inválida (400), permiso insuficiente (403) u otro error.</exception>
    Task<LookupResponse> LookupUsersAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default);

    /// <summary>Lista las sesiones propias del usuario autenticado.</summary>
    /// <param name="page">Página, desde 1.</param>
    /// <param name="pageSize">Tamaño de página, de 1 a 100.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>La página de sesiones.</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task<SessionList> ListSessionsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);

    /// <summary>Revoca una sesión propia y sus refresh tokens. Es idempotente.</summary>
    /// <param name="sessionId">Identificador de la sesión.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns><see langword="true"/> si se revocó; <see langword="false"/> si no existe o es ajena (404).</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task<bool> RevokeSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Revoca todas las sesiones del usuario y sus refresh tokens. Es idempotente.</summary>
    /// <param name="keepCurrentSession">Si es <see langword="true"/>, mantiene la sesión actual.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Tarea completada cuando la revocación se ha aplicado.</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task RevokeAllSessionsAsync(bool keepCurrentSession = true, CancellationToken cancellationToken = default);

    /// <summary>Cierra la sesión actual. El access token sigue siendo válido hasta su <c>exp</c>.</summary>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Tarea completada cuando la sesión se ha cerrado.</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task LogoutAsync(CancellationToken cancellationToken = default);

    /// <summary>Obtiene el catálogo versionado de roles.</summary>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El catálogo de roles.</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task<RoleCatalog> GetRoleCatalogAsync(CancellationToken cancellationToken = default);

    /// <summary>Obtiene el catálogo versionado de permisos de G1.</summary>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El catálogo de permisos.</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task<PermissionCatalog> GetPermissionCatalogAsync(CancellationToken cancellationToken = default);
}
