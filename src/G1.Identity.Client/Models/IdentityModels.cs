namespace G1.Identity.Client.Models;

/// <summary>
/// Identidad del usuario autenticado y sus permisos efectivos (<c>GET /api/v1/identity/me</c>).
/// </summary>
/// <param name="UserId">Identificador opaco y estable (<c>usr_…</c>). Guárdalo como referencia; no lo interpretes.</param>
/// <param name="DisplayName">Nombre visible.</param>
/// <param name="Email">Correo del propio usuario.</param>
/// <param name="EmailVerified">Indica si el correo está verificado.</param>
/// <param name="PhoneVerified">Indica si el teléfono está verificado.</param>
/// <param name="Roles">Códigos de rol efectivos (ver <see cref="G1Roles"/>).</param>
/// <param name="Permissions">Códigos de permiso efectivos (ver <see cref="G1Permissions"/>).</param>
/// <param name="SessionId">Identificador de la sesión actual (<c>ses_…</c>).</param>
/// <param name="AuthenticatedAt">Momento de autenticación (UTC).</param>
/// <param name="ExpiresAt">Expiración de la sesión por inactividad (UTC).</param>
/// <param name="AuthenticationMethods">Métodos de autenticación usados.</param>
public sealed record MeResponse(
    string UserId,
    string DisplayName,
    string Email,
    bool EmailVerified,
    bool PhoneVerified,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    string SessionId,
    DateTimeOffset AuthenticatedAt,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<string> AuthenticationMethods)
{
    /// <summary>Indica si el usuario tiene el permiso indicado. Los códigos desconocidos se tratan como no concedidos.</summary>
    /// <param name="permission">Código de permiso.</param>
    /// <returns><see langword="true"/> si el permiso está concedido.</returns>
    public bool HasPermission(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);

    /// <summary>Indica si el usuario tiene el rol indicado.</summary>
    /// <param name="role">Código de rol.</param>
    /// <returns><see langword="true"/> si el rol está asignado.</returns>
    public bool IsInRole(string role) => Roles.Contains(role, StringComparer.Ordinal);
}

/// <summary>
/// Resumen mínimo de otro usuario. No incluye correo, teléfono ni datos del tutor.
/// </summary>
/// <param name="UserId">Identificador opaco del usuario.</param>
/// <param name="DisplayName">Nombre visible.</param>
/// <param name="Roles">Códigos de rol.</param>
/// <param name="Active">Indica si la cuenta está activa.</param>
public sealed record UserSummary(string UserId, string DisplayName, IReadOnlyList<string> Roles, bool Active);

/// <summary>
/// Petición de resolución de usuarios por lote (máximo 100 identificadores).
/// </summary>
/// <param name="UserIds">Identificadores a resolver.</param>
public sealed record LookupRequest(IReadOnlyList<string> UserIds);

/// <summary>
/// Resultado de la resolución por lote.
/// </summary>
/// <param name="Users">Usuarios encontrados y visibles.</param>
/// <param name="Missing">Identificadores inexistentes o no visibles.</param>
public sealed record LookupResponse(IReadOnlyList<UserSummary> Users, IReadOnlyList<string> Missing);

/// <summary>
/// Sesión propia del usuario autenticado. No contiene IP ni secretos.
/// </summary>
/// <param name="SessionId">Identificador de la sesión.</param>
/// <param name="Current">Indica si es la sesión de la petición actual.</param>
/// <param name="CreatedAt">Creación (UTC).</param>
/// <param name="LastSeenAt">Última actividad (UTC).</param>
/// <param name="ExpiresAt">Expiración por inactividad (UTC).</param>
/// <param name="ClientId">Cliente OAuth que inició la sesión.</param>
/// <param name="DeviceLabel">Etiqueta legible del dispositivo.</param>
public sealed record SessionInfo(
    string SessionId,
    bool Current,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt,
    string ClientId,
    string DeviceLabel);

/// <summary>
/// Página de sesiones propias.
/// </summary>
/// <param name="Items">Sesiones de la página.</param>
/// <param name="Page">Número de página (desde 1).</param>
/// <param name="PageSize">Tamaño de página (máximo 100).</param>
/// <param name="Total">Total de sesiones activas.</param>
public sealed record SessionList(IReadOnlyList<SessionInfo> Items, int Page, int PageSize, int Total);

/// <summary>
/// Cuerpo de <c>POST /api/v1/identity/sessions/revoke-all</c>.
/// </summary>
/// <param name="KeepCurrentSession">Si es <see langword="true"/>, la sesión actual sigue activa.</param>
public sealed record RevokeAllRequest(bool KeepCurrentSession = true);

/// <summary>
/// Rol del catálogo.
/// </summary>
/// <param name="Code">Código estable en inglés.</param>
/// <param name="Label">Etiqueta en castellano.</param>
/// <param name="Description">Descripción en castellano.</param>
/// <param name="Kind"><c>common</c> (rol común de G1) o <c>module</c> (lo asigna el módulo propietario).</param>
/// <param name="OwnerModule">Módulo propietario: <c>G1</c>, <c>G2</c> o <c>G4</c>.</param>
public sealed record RoleDefinition(string Code, string Label, string Description, string Kind, string OwnerModule);

/// <summary>
/// Permiso del catálogo.
/// </summary>
/// <param name="Code">Código estable con espacio de nombres.</param>
/// <param name="Label">Etiqueta en castellano.</param>
/// <param name="OwnerModule">Módulo propietario (<c>G1</c>).</param>
/// <param name="Description">Descripción en castellano.</param>
public sealed record PermissionDefinition(string Code, string Label, string OwnerModule, string Description);

/// <summary>
/// Catálogo versionado de roles.
/// </summary>
/// <param name="CatalogVersion">Versión del catálogo.</param>
/// <param name="Provisional">Indica si el catálogo aún no está ratificado.</param>
/// <param name="Items">Roles.</param>
public sealed record RoleCatalog(string CatalogVersion, bool Provisional, IReadOnlyList<RoleDefinition> Items);

/// <summary>
/// Catálogo versionado de permisos de G1.
/// </summary>
/// <param name="CatalogVersion">Versión del catálogo.</param>
/// <param name="Provisional">Indica si el catálogo aún no está ratificado.</param>
/// <param name="Items">Permisos.</param>
public sealed record PermissionCatalog(string CatalogVersion, bool Provisional, IReadOnlyList<PermissionDefinition> Items);

/// <summary>
/// Persona ficticia del mock (solo desarrollo y pruebas).
/// </summary>
/// <param name="Key">Clave estable del fixture (por ejemplo, <c>coach.ana</c>).</param>
/// <param name="UserId">Identificador opaco y estable.</param>
/// <param name="DisplayName">Nombre visible ficticio.</param>
/// <param name="Email">Correo ficticio.</param>
/// <param name="EmailVerified">Estado de verificación del correo.</param>
/// <param name="PhoneVerified">Estado de verificación del teléfono.</param>
/// <param name="Status">Estado de la cuenta: <c>active</c>, <c>inactive</c> o <c>locked</c>.</param>
/// <param name="VerificationStatus">Lo que responde <c>/users/{userId}/verification</c>: <c>active</c> o <c>inactive</c>.</param>
/// <param name="IsMinor">Indica si es menor de edad.</param>
/// <param name="Roles">Códigos de rol.</param>
/// <param name="Permissions">Permisos explícitos de G1 (no se deducen de los roles).</param>
/// <param name="Channels">Canales de contacto con su verificación y consentimiento para <c>club-notification</c>.</param>
/// <param name="Delegations">Delegaciones activas que tiene como tutor.</param>
/// <param name="AuthenticationMethods">Métodos de autenticación.</param>
/// <param name="Labels">Etiquetas del caso que cubre.</param>
public sealed record Persona(
    string Key,
    string UserId,
    string DisplayName,
    string Email,
    bool EmailVerified,
    bool PhoneVerified,
    string Status,
    string VerificationStatus,
    bool IsMinor,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<PersonaChannel> Channels,
    IReadOnlyList<Delegation> Delegations,
    IReadOnlyList<string> AuthenticationMethods,
    IReadOnlyList<string> Labels);

/// <summary>
/// Canal de contacto de una persona del mock, incluidos los no verificados o sin consentimiento.
/// </summary>
/// <param name="Type"><c>email</c> o <c>phone</c>.</param>
/// <param name="Address">Dirección ficticia.</param>
/// <param name="Verified">Indica si está verificado.</param>
/// <param name="Consented">Indica si hay consentimiento para <c>club-notification</c>.</param>
public sealed record PersonaChannel(string Type, string Address, bool Verified, bool Consented);

/// <summary>
/// Página de personas del mock.
/// </summary>
/// <param name="FixtureVersion">Versión del conjunto de fixtures.</param>
/// <param name="Items">Personas.</param>
/// <param name="Page">Número de página.</param>
/// <param name="PageSize">Tamaño de página.</param>
/// <param name="Total">Total de personas.</param>
public sealed record PersonaList(string FixtureVersion, IReadOnlyList<Persona> Items, int Page, int PageSize, int Total);

/// <summary>
/// Error de la API de identidad (<c>application/problem+json</c>, RFC 9457).
/// </summary>
/// <param name="Type">URI del tipo de error.</param>
/// <param name="Title">Título legible.</param>
/// <param name="Status">Código HTTP.</param>
/// <param name="Detail">Detalle legible.</param>
/// <param name="Instance">Ruta de la petición.</param>
/// <param name="Code">Código estable (ver <see cref="G1ErrorCodes"/>).</param>
/// <param name="TraceId">Identificador de traza.</param>
/// <param name="Errors">Errores por campo, cuando es seguro exponerlos.</param>
public sealed record G1Problem(
    string Type,
    string Title,
    int Status,
    string? Detail,
    string? Instance,
    string Code,
    string TraceId,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string[]>? Errors = null);

/// <summary>
/// Estado de una identidad (<c>GET /api/v1/identity/users/{userId}/verification</c>).
/// </summary>
/// <param name="UserId">Identificador opaco del usuario.</param>
/// <param name="Status"><c>active</c> o <c>inactive</c> (ver <see cref="IdentityStatuses"/>).</param>
public sealed record IdentityVerification(string UserId, string Status)
{
    /// <summary>Indica si la identidad está activa. G3 solo crea la membresía en ese caso.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsActive => string.Equals(Status, IdentityStatuses.Active, StringComparison.Ordinal);
}

/// <summary>
/// Valores de <see cref="IdentityVerification.Status"/>.
/// </summary>
public static class IdentityStatuses
{
    /// <summary>La identidad existe y está activa.</summary>
    public const string Active = "active";

    /// <summary>La identidad existe pero no está activa.</summary>
    public const string Inactive = "inactive";
}

/// <summary>
/// Delegación activa del tutor autenticado sobre un menor (<c>GET /api/v1/identity/me/delegations/{subjectUserId}</c>).
/// </summary>
/// <param name="SubjectUserId">Menor sobre el que actúa el tutor.</param>
/// <param name="Status">Siempre <c>active</c>; sin delegación la API responde 404.</param>
/// <param name="Modules">Módulos delegados (ver <see cref="DelegationModules"/>).</param>
public sealed record Delegation(string SubjectUserId, string Status, IReadOnlyList<string> Modules)
{
    /// <summary>Indica si la delegación cubre el módulo.</summary>
    /// <param name="module">Módulo (ver <see cref="DelegationModules"/>).</param>
    /// <returns><see langword="true"/> si está delegado.</returns>
    public bool Covers(string module) => Modules.Contains(module, StringComparer.Ordinal);
}

/// <summary>
/// Módulos que puede cubrir una delegación.
/// </summary>
public static class DelegationModules
{
    /// <summary>Gestión deportiva (G2).</summary>
    public const string Deportiva = "deportiva";

    /// <summary>Socios y cuotas (G3).</summary>
    public const string Socios = "socios";
}

/// <summary>
/// Propósitos admitidos al consultar contactos.
/// </summary>
public static class ContactPurposes
{
    /// <summary>Notificaciones del club (G4).</summary>
    public const string ClubNotification = "club-notification";
}

/// <summary>
/// Cuerpo de <c>POST /api/v1/identity/contacts/lookup</c>.
/// </summary>
/// <param name="Purpose">Propósito; en v1 solo <c>club-notification</c>.</param>
/// <param name="UserIds">Entre 1 y 100 identificadores.</param>
public sealed record ContactsLookupRequest(string Purpose, IReadOnlyList<string> UserIds);

/// <summary>
/// Respuesta de <c>POST /api/v1/identity/contacts/lookup</c>. Una persona sin canal autorizado no aparece.
/// </summary>
/// <param name="Items">Personas con al menos un canal verificado y consentido.</param>
public sealed record ContactsLookupResponse(IReadOnlyList<ContactEntry> Items);

/// <summary>
/// Canales autorizados de una persona.
/// </summary>
/// <param name="UserId">Identificador opaco del usuario.</param>
/// <param name="Channels">Canales verificados y consentidos.</param>
public sealed record ContactEntry(string UserId, IReadOnlyList<ContactChannel> Channels);

/// <summary>
/// Canal verificado y consentido. G4 no debe conservar copias.
/// </summary>
/// <param name="Type"><c>email</c> o <c>phone</c>.</param>
/// <param name="Address">Dirección de correo o teléfono E.164.</param>
/// <param name="Verified">Siempre <see langword="true"/>.</param>
/// <param name="ConsentedAt">Momento del consentimiento (UTC).</param>
public sealed record ContactChannel(string Type, string Address, bool Verified, DateTimeOffset ConsentedAt);
