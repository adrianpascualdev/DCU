namespace G1.Identity.Client;

/// <summary>
/// Configuración para consumir G1 desde la API de un módulo (sección <c>G1Identity</c> por defecto).
/// </summary>
/// <example>
/// <code>
/// "G1Identity": {
///   "Authority": "https://localhost:7180",
///   "Audience": "g2-api"
/// }
/// </code>
/// </example>
public sealed class G1IdentityOptions
{
    /// <summary>Nombre por defecto de la sección de configuración.</summary>
    public const string DefaultSectionName = "G1Identity";

    /// <summary>Emisor OIDC de G1 (mock o servidor real). Se usa para el descubrimiento y como base del cliente HTTP.</summary>
    public Uri? Authority { get; set; }

    /// <summary>Audiencia que debe contener el access token para que tu API lo acepte (por ejemplo, <c>g2-api</c>).</summary>
    public string? Audience { get; set; }

    /// <summary>Audiencias adicionales aceptadas, además de <see cref="Audience"/>.</summary>
    public IList<string> AdditionalAudiences { get; } = [];

    /// <summary>Exige HTTPS para obtener los metadatos OIDC. Desactívalo solo en desarrollo con el mock por HTTP.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Tolerancia de reloj al validar <c>exp</c> y <c>nbf</c>. Por defecto, 2 minutos (D-004).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Escribe los 401 y 403 como <c>application/problem+json</c> con los códigos de <see cref="G1ErrorCodes"/>.
    /// </summary>
    public bool WriteProblemDetails { get; set; } = true;

    /// <summary>
    /// Manejador HTTP para descargar los metadatos y el JWKS. Solo para pruebas de integración.
    /// </summary>
    public HttpMessageHandler? BackchannelHttpHandler { get; set; }

    internal void Validate()
    {
        if (Authority is null || !Authority.IsAbsoluteUri)
        {
            throw new InvalidOperationException(
                $"Configura '{DefaultSectionName}:Authority' con la URL absoluta del emisor de G1 (por ejemplo, https://localhost:7180).");
        }

        if (string.IsNullOrWhiteSpace(Audience) && AdditionalAudiences.Count == 0)
        {
            throw new InvalidOperationException(
                $"Configura '{DefaultSectionName}:Audience' con la audiencia de tu API (por ejemplo, {G1Audiences.G2Api}).");
        }
    }

    internal IEnumerable<string> GetValidAudiences()
    {
        if (!string.IsNullOrWhiteSpace(Audience))
        {
            yield return Audience;
        }

        foreach (var audience in AdditionalAudiences)
        {
            yield return audience;
        }
    }
}
