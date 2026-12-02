using G1.Identity.Client.Models;

namespace G1.Identity.Client;

/// <summary>
/// Cliente tipado de la API de identidad de G1 (<c>/api/v1/identity</c>).
/// </summary>
/// <remarks>
/// El token lo adjunta el <see cref="HttpClient"/>: de servicio con
/// <see cref="G1IdentityClientBuilderExtensions.UseG1ServiceCredentials"/> (verificación y contactos) o del usuario con
/// <see cref="G1IdentityClientBuilderExtensions.ForwardCurrentUserAccessToken"/> (delegaciones, <c>/me</c>).
/// Los errores de la API se lanzan como <see cref="G1IdentityApiException"/>. Una caída de G1 nunca se trata como verificación correcta.
/// </remarks>
public interface IG1IdentityClient
{
    /// <summary>
    /// Verifica si una identidad existe y está activa. Token de servicio con <see cref="G1Permissions.UsersVerify"/> (<c>g3-service</c>).
    /// </summary>
    /// <param name="userId">Identificador opaco del usuario.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El estado, o <see langword="null"/> si la identidad no existe (404 <c>USER_NOT_FOUND</c>).</returns>
    /// <exception cref="G1IdentityApiException">401, 403 u otro error: no crees la membresía; reintenta.</exception>
    /// <exception cref="HttpRequestException">G1 no responde: no crees la membresía; reintenta.</exception>
    Task<IdentityVerification?> VerifyUserAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Consulta la delegación activa del usuario autenticado (tutor) sobre un menor. Token del usuario con audiencia <c>identity-api</c>.
    /// </summary>
    /// <param name="subjectUserId">Menor sobre el que se quiere actuar.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>La delegación, o <see langword="null"/> si no existe (404 <c>DELEGATION_NOT_FOUND</c>).</returns>
    /// <exception cref="G1IdentityApiException">401 u otro error.</exception>
    Task<Delegation?> GetDelegationAsync(string subjectUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Obtiene los canales verificados y consentidos para <c>club-notification</c>. Token de servicio con
    /// <see cref="G1Permissions.ContactsRead"/> (<c>g4-service</c>). Divide en lotes de 100. No guardes copias.
    /// </summary>
    /// <param name="userIds">Identificadores (por ejemplo, los destinatarios que devuelve G3).</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>Las personas con algún canal autorizado; las demás no aparecen.</returns>
    /// <exception cref="G1IdentityApiException">400, 401, 403, 429 u otro error.</exception>
    Task<ContactsLookupResponse> LookupContactsAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default);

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

    /// <summary>Revoca una sesión propia. Es idempotente.</summary>
    /// <param name="sessionId">Identificador de la sesión.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns><see langword="true"/> si se revocó; <see langword="false"/> si no existe o es ajena (404).</returns>
    /// <exception cref="G1IdentityApiException">Credencial ausente o inválida u otro error.</exception>
    Task<bool> RevokeSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Revoca todas las sesiones del usuario. Es idempotente.</summary>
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
