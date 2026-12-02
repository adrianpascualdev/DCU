namespace G1.Identity.Client;

/// <summary>
/// Scopes publicados por G1 (acuerdo G1 v1.1). <c>offline_access</c> no está habilitado.
/// </summary>
public static class G1Scopes
{
    /// <summary>Obligatorio en el login; emite el ID token.</summary>
    public const string OpenId = "openid";

    /// <summary>Nombre visible y roles en el ID token.</summary>
    public const string Profile = "profile";

    /// <summary>Correo propio. Pídelo solo si una función lo necesita.</summary>
    public const string Email = "email";

    /// <summary>API de identidad de G1 (audiencia <c>identity-api</c>).</summary>
    public const string IdentityApi = "identity.api";

    /// <summary>API deportiva de G2 (audiencia <c>deportiva-api</c>).</summary>
    public const string DeportivaApi = "deportiva.api";

    /// <summary>API de socios de G3 (audiencia <c>socios-api</c>).</summary>
    public const string SociosApi = "socios.api";

    /// <summary>API de G4 (audiencia <c>g4-api</c>).</summary>
    public const string G4Api = "g4.api";

    /// <summary>Scopes de recurso y la única audiencia que corresponde a cada uno.</summary>
    public static IReadOnlyDictionary<string, string> ResourceAudiences { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [IdentityApi] = G1Audiences.IdentityApi,
        [DeportivaApi] = G1Audiences.DeportivaApi,
        [SociosApi] = G1Audiences.SociosApi,
        [G4Api] = G1Audiences.G4Api,
    };
}

/// <summary>
/// Audiencias exactas de cada API. Cada access token contiene una sola.
/// </summary>
public static class G1Audiences
{
    /// <summary>API de identidad de G1.</summary>
    public const string IdentityApi = "identity-api";

    /// <summary>API deportiva de G2.</summary>
    public const string DeportivaApi = "deportiva-api";

    /// <summary>API de socios de G3.</summary>
    public const string SociosApi = "socios-api";

    /// <summary>API de G4.</summary>
    public const string G4Api = "g4-api";
}

/// <summary>
/// Clientes OAuth registrados en G1.
/// </summary>
public static class G1Clients
{
    /// <summary>Frontend de G2: público, Authorization Code + PKCE S256.</summary>
    public const string G2Web = "g2-web";

    /// <summary>Frontend de G3: público, Authorization Code + PKCE S256.</summary>
    public const string G3Web = "g3-web";

    /// <summary>Frontend de G4: público, Authorization Code + PKCE S256.</summary>
    public const string G4Web = "g4-web";

    /// <summary>Backend de G3: confidencial, Client Credentials.</summary>
    public const string G3Service = "g3-service";

    /// <summary>Backend de G4: confidencial, Client Credentials.</summary>
    public const string G4Service = "g4-service";
}
