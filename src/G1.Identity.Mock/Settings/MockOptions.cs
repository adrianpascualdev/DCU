using System.ComponentModel.DataAnnotations;
using G1.Identity.Client;

namespace G1.Identity.Mock.Settings;

/// <summary>
/// Configuración del mock de identidad (sección <c>G1Mock</c>).
/// </summary>
public sealed class MockOptions
{
    /// <summary>Nombre de la sección de configuración.</summary>
    public const string SectionName = "G1Mock";

    /// <summary>Emisor publicado en el descubrimiento y en el claim <c>iss</c>.</summary>
    [Required]
    [Url]
    public string Issuer { get; set; } = "https://localhost:7180";

    /// <summary>Audiencias del access token. La primera debe ser <c>identity-api</c> (D-016, provisional).</summary>
    [MinLength(1)]
    public List<string> Audiences { get; set; } =
        [G1Audiences.IdentityApi, G1Audiences.G2Api, G1Audiences.G3Api, G1Audiences.G4Api];

    /// <summary>Clientes OAuth públicos registrados.</summary>
    [MinLength(1)]
    public List<MockClientOptions> Clients { get; set; } = [];

    /// <summary>Vigencias de tokens y sesiones (D-004, valores de desarrollo).</summary>
    public MockLifetimeOptions Lifetimes { get; set; } = new();

    /// <summary>Si tiene valor, <c>POST /api/v1/identity/mock/reset</c> exige la cabecera <c>X-Mock-Reset-Token</c> con este valor.</summary>
    public string? ResetToken { get; set; }

    /// <summary>Peticiones por minuto y por IP antes de responder 429.</summary>
    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 600;
}

/// <summary>
/// Cliente OAuth público del mock. Solo Authorization Code + PKCE S256.
/// </summary>
public sealed class MockClientOptions
{
    /// <summary>Identificador del cliente (<c>cli_…</c>).</summary>
    [Required]
    [RegularExpression("^cli_[a-z0-9_]+$")]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Nombre legible del cliente.</summary>
    [Required]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>URIs de redirección con coincidencia exacta.</summary>
    [MinLength(1)]
    public List<string> RedirectUris { get; set; } = [];

    /// <summary>URIs de retorno tras logout con coincidencia exacta.</summary>
    public List<string> PostLogoutRedirectUris { get; set; } = [];
}

/// <summary>
/// Vigencias de desarrollo y pruebas aprobadas en D-004.
/// </summary>
public sealed class MockLifetimeOptions
{
    /// <summary>Vigencia del código de autorización.</summary>
    public TimeSpan AuthorizationCode { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Vigencia del access token.</summary>
    public TimeSpan AccessToken { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Vigencia del ID token.</summary>
    public TimeSpan IdToken { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Vigencia del refresh token rotativo.</summary>
    public TimeSpan RefreshToken { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Expiración de la sesión por inactividad.</summary>
    public TimeSpan SessionIdle { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Expiración absoluta de la sesión.</summary>
    public TimeSpan SessionAbsolute { get; set; } = TimeSpan.FromHours(12);

    /// <summary>Tolerancia de reloj al validar tokens.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(2);
}
