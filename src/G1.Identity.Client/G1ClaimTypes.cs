namespace G1.Identity.Client;

/// <summary>
/// Nombres de los claims que emite G1 en sus tokens de acceso e identidad.
/// </summary>
public static class G1ClaimTypes
{
    /// <summary>Identificador opaco del usuario (<c>userId</c>).</summary>
    public const string Subject = "sub";

    /// <summary>Identificador de la sesión (<c>sessionId</c>).</summary>
    public const string SessionId = "sid";

    /// <summary>Nombre visible del usuario.</summary>
    public const string Name = "name";

    /// <summary>Correo del usuario autenticado; solo en el ID token y en userinfo con el scope <c>email</c>.</summary>
    public const string Email = "email";

    /// <summary>Códigos de rol efectivos en el momento de emisión.</summary>
    public const string Roles = "roles";

    /// <summary>Códigos de permiso efectivos en el momento de emisión.</summary>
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
