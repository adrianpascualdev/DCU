using System.ComponentModel.DataAnnotations;

namespace G1.Identity.Mock.Settings;

/// <summary>
/// Configuración del mock de identidad (sección <c>G1Mock</c>).
/// </summary>
public sealed class MockOptions
{
    /// <summary>Nombre de la sección de configuración.</summary>
    public const string SectionName = "G1Mock";

    /// <summary>Emisor publicado en el descubrimiento y en el claim <c>iss</c>. Se configura por entorno.</summary>
    [Required]
    [Url]
    public string Issuer { get; set; } = "https://localhost:7180";

    /// <summary>Clientes OAuth registrados (acuerdo G1 v1.1).</summary>
    [MinLength(1)]
    public List<MockClientOptions> Clients { get; set; } = [];

    /// <summary>
    /// Secretos de los clientes confidenciales, por <c>client_id</c>. Se dan por entorno
    /// (<c>G1Mock__ClientSecrets__g4-service</c>) o, solo en desarrollo, en <c>appsettings.Development.json</c> con valores de prueba.
    /// </summary>
    public Dictionary<string, string> ClientSecrets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Vigencias de tokens y sesiones.</summary>
    public MockLifetimeOptions Lifetimes { get; set; } = new();

    /// <summary>Si tiene valor, <c>POST /api/v1/identity/mock/reset</c> exige la cabecera <c>X-Mock-Reset-Token</c> con este valor.</summary>
    public string? ResetToken { get; set; }

    /// <summary>Peticiones por minuto y por IP antes de responder 429.</summary>
    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 600;
}

/// <summary>Tipo de cliente OAuth.</summary>
public enum MockClientType
{
    /// <summary>Aplicación de navegador sin secreto: Authorization Code + PKCE S256.</summary>
    Public,

    /// <summary>Backend con secreto: Client Credentials.</summary>
    Confidential,
}

/// <summary>
/// Cliente OAuth del mock.
/// </summary>
public sealed class MockClientOptions
{
    /// <summary>Identificador del cliente (por ejemplo, <c>g3-web</c> o <c>g4-service</c>).</summary>
    [Required]
    [RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$")]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Nombre legible del cliente.</summary>
    [Required]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Tipo de cliente.</summary>
    public MockClientType Type { get; set; } = MockClientType.Public;

    /// <summary>Scopes que puede pedir el cliente.</summary>
    [MinLength(1)]
    public List<string> AllowedScopes { get; set; } = [];

    /// <summary>Permisos de servicio concedidos (solo confidenciales). Cada uno se emite solo para la audiencia de su prefijo.</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>URIs de redirección con coincidencia exacta (solo públicos).</summary>
    public List<string> RedirectUris { get; set; } = [];

    /// <summary>URIs de retorno tras logout con coincidencia exacta (solo públicos).</summary>
    public List<string> PostLogoutRedirectUris { get; set; } = [];

    internal bool IsValid(IReadOnlyDictionary<string, string> secrets) => Type switch
    {
        MockClientType.Public => RedirectUris.Count > 0 && Permissions.Count == 0 && !secrets.ContainsKey(ClientId),
        MockClientType.Confidential => secrets.TryGetValue(ClientId, out var secret) && secret.Length >= 16
            && RedirectUris.Count == 0 && PostLogoutRedirectUris.Count == 0,
        _ => false,
    };
}

/// <summary>
/// Vigencias de desarrollo y pruebas.
/// </summary>
public sealed class MockLifetimeOptions
{
    /// <summary>Vigencia del código de autorización.</summary>
    public TimeSpan AuthorizationCode { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Vigencia del access token.</summary>
    public TimeSpan AccessToken { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Vigencia del ID token.</summary>
    public TimeSpan IdToken { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Expiración de la sesión por inactividad.</summary>
    public TimeSpan SessionIdle { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Expiración absoluta de la sesión.</summary>
    public TimeSpan SessionAbsolute { get; set; } = TimeSpan.FromHours(12);

    /// <summary>Tolerancia de reloj al validar tokens.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(2);
}
