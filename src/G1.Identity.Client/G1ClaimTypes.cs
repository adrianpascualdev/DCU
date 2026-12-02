namespace G1.Identity.Client;

/// <summary>
/// Nombres de los claims que emite G1.
/// </summary>
public static class G1ClaimTypes
{
    /// <summary>
    /// <c>userId</c> opaco y estable de la persona. En un token de servicio, el <c>client_id</c> del servicio.
    /// </summary>
    public const string Subject = "sub";

    /// <summary>Sesión de G1 (solo tokens de usuario).</summary>
    public const string SessionId = "sid";

    /// <summary>Nombre visible.</summary>
    public const string Name = "name";

    /// <summary>Correo del propio usuario; solo en el ID token y en userinfo con el scope <c>email</c>.</summary>
    public const string Email = "email";

    /// <summary>Roles comunes y de módulo.</summary>
    public const string Roles = "roles";

    /// <summary>Concesiones explícitas, filtradas a la audiencia del token.</summary>
    public const string Permissions = "permissions";

    /// <summary>Estado de verificación del correo.</summary>
    public const string EmailVerified = "email_verified";

    /// <summary>Estado de verificación del teléfono.</summary>
    public const string PhoneVerified = "phone_verified";

    /// <summary>Cliente OAuth que obtuvo el token.</summary>
    public const string ClientId = "client_id";

    /// <summary>Scopes concedidos, separados por espacios.</summary>
    public const string Scope = "scope";
}
