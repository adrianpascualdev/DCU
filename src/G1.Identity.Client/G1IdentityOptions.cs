namespace G1.Identity.Client;

/// <summary>
/// Configuración para consumir G1 desde la API de un módulo (sección <c>Identity</c> por defecto).
/// </summary>
/// <remarks>
/// El emisor se configura por entorno: <c>Identity:Authority</c> o, si falta, la variable <c>OIDC_AUTHORITY</c>.
/// No fijes hosts ni claves en el código.
/// </remarks>
/// <example>
/// <code>
/// "Identity": {
///   "Authority": "https://localhost:7180",
///   "Audience": "socios-api"
/// }
/// </code>
/// </example>
public sealed class G1IdentityOptions
{
    /// <summary>Nombre por defecto de la sección de configuración.</summary>
    public const string DefaultSectionName = "Identity";

    /// <summary>Clave alternativa del emisor en la raíz de la configuración.</summary>
    public const string AuthorityEnvironmentKey = "OIDC_AUTHORITY";

    /// <summary>Emisor OIDC de G1 (mock o servidor real). Se usa para el descubrimiento y como base del cliente HTTP.</summary>
    public Uri? Authority { get; set; }

    /// <summary>Audiencia exacta de tu API (<c>deportiva-api</c>, <c>socios-api</c>, <c>g4-api</c> o <c>identity-api</c>).</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Scope que debe incluir el token. Si es <see langword="null"/>, se usa el de la audiencia (por ejemplo, <c>socios.api</c> para <c>socios-api</c>).
    /// </summary>
    public string? RequiredScope { get; set; }

    /// <summary>Exige HTTPS para obtener los metadatos OIDC. Desactívalo solo en desarrollo con el mock por HTTP.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Tolerancia de reloj al validar <c>exp</c> y <c>nbf</c>. Por defecto, 2 minutos.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Escribe los 401 y 403 como <c>application/problem+json</c> con los códigos de <see cref="G1ErrorCodes"/>.
    /// </summary>
    public bool WriteProblemDetails { get; set; } = true;

    /// <summary>Credenciales del cliente de servicio (<c>g3-service</c>, <c>g4-service</c>) para llamadas entre backends.</summary>
    public G1ServiceClientOptions ServiceClient { get; set; } = new();

    /// <summary>
    /// Manejador HTTP para descargar los metadatos y el JWKS. Solo para pruebas de integración.
    /// </summary>
    public HttpMessageHandler? BackchannelHttpHandler { get; set; }

    internal string? EffectiveRequiredScope =>
        RequiredScope ?? G1Scopes.ResourceAudiences.FirstOrDefault(pair => pair.Value == Audience).Key;

    internal void Validate()
    {
        if (Authority is null || !Authority.IsAbsoluteUri)
        {
            throw new InvalidOperationException(
                $"Configura '{DefaultSectionName}:Authority' u '{AuthorityEnvironmentKey}' con la URL absoluta del emisor de G1 (por ejemplo, https://localhost:7180).");
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException(
                $"Configura '{DefaultSectionName}:Audience' con la audiencia exacta de tu API (por ejemplo, {G1Audiences.SociosApi}).");
        }
    }
}

/// <summary>
/// Credenciales de un cliente confidencial de G1. El secreto se lee del gestor de secretos o de variables de entorno, nunca del código.
/// </summary>
public sealed class G1ServiceClientOptions
{
    /// <summary>Identificador del cliente de servicio (por ejemplo, <c>g4-service</c>).</summary>
    public string? ClientId { get; set; }

    /// <summary>Secreto del cliente de servicio.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>Margen para renovar el token antes de que caduque.</summary>
    public TimeSpan RefreshBeforeExpiry { get; set; } = TimeSpan.FromSeconds(30);
}
