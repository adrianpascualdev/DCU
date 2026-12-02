namespace G1.Identity.Client;

/// <summary>
/// Permisos de la API de identidad de G1 (audiencia <c>identity-api</c>).
/// </summary>
/// <remarks>
/// Los permisos son concesiones explícitas: no se deducen de los roles. Un permiso desconocido se trata como no concedido.
/// </remarks>
public static class G1Permissions
{
    /// <summary>Verificar si una identidad existe y está activa. Concedido a <c>g3-service</c>.</summary>
    public const string UsersVerify = "identity.users.verify";

    /// <summary>Consultar los contactos verificados y consentidos. Concedido a <c>g4-service</c>.</summary>
    public const string ContactsRead = "identity.contacts.read";

    /// <summary>Consultar el resumen mínimo de otro usuario (uso interno de G1).</summary>
    public const string UsersSummaryRead = "identity.users.summary.read";

    /// <summary>Resolver usuarios por lote (uso interno de G1).</summary>
    public const string UsersLookup = "identity.users.lookup";

    /// <summary>Todos los permisos de G1.</summary>
    public static IReadOnlyList<string> All { get; } = [UsersVerify, ContactsRead, UsersSummaryRead, UsersLookup];
}

/// <summary>
/// Permisos de servicio de otros módulos que G1 emite en los tokens de <c>g4-service</c> (acuerdo G1 v1.1).
/// </summary>
/// <remarks>Su propietario es el módulo de la audiencia; G1 solo los emite.</remarks>
public static class G1ModulePermissions
{
    /// <summary>G2: consultar el ámbito deportivo de un usuario.</summary>
    public const string DeportivaScopeRead = "deportiva.scope.read";

    /// <summary>G2: consultar actividades y el feed de eventos.</summary>
    public const string DeportivaIntegrationRead = "deportiva.integration.read";

    /// <summary>G3: consultar el estado vigente de una cuota.</summary>
    public const string SociosQuotaStatusRead = "socios.quota.status.read";

    /// <summary>G3: consumir el feed de eventos de cuotas.</summary>
    public const string SociosEventsRead = "socios.events.read";

    /// <summary>G3: resolver destinatarios de un colectivo.</summary>
    public const string SociosRecipientsResolve = "socios.recipients.resolve";
}
