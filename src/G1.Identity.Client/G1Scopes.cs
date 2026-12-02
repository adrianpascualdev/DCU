namespace G1.Identity.Client;

/// <summary>
/// Scopes OAuth/OIDC publicados por G1 en v1.
/// </summary>
public static class G1Scopes
{
    /// <summary>Obligatorio para OIDC; emite el ID token.</summary>
    public const string OpenId = "openid";

    /// <summary>Nombre visible del usuario.</summary>
    public const string Profile = "profile";

    /// <summary>Correo y su verificación del propio usuario.</summary>
    public const string Email = "email";

    /// <summary>Solicita refresh token rotativo.</summary>
    public const string OfflineAccess = "offline_access";

    /// <summary>Acceso a la API de identidad de G1.</summary>
    public const string IdentityApi = "identity.api";
}

/// <summary>
/// Audiencias que el mock incluye en los access tokens (D-016, provisional).
/// </summary>
public static class G1Audiences
{
    /// <summary>API de identidad de G1.</summary>
    public const string IdentityApi = "identity-api";

    /// <summary>API de G2 (Gestión Deportiva).</summary>
    public const string G2Api = "g2-api";

    /// <summary>API de G3 (Socios y Cuotas).</summary>
    public const string G3Api = "g3-api";

    /// <summary>API de G4 (Comunicaciones y Equipaciones).</summary>
    public const string G4Api = "g4-api";
}
