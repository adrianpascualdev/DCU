namespace G1.Identity.Client;

/// <summary>
/// Códigos de rol que G1 serializa en el claim <c>roles</c> (acuerdo G1 v1.1).
/// </summary>
/// <remarks>
/// Un rol no concede acceso por sí solo: cada módulo decide sus permisos y ámbitos.
/// Trata cualquier código no listado como desconocido y no concedas nada por él.
/// </remarks>
public static class G1Roles
{
    /// <summary>Administrador del club (común). No recibe permisos deportivos implícitos.</summary>
    public const string ClubAdmin = "club_admin";

    /// <summary>Entrenador (común). El ámbito lo resuelve G2.</summary>
    public const string Coach = "coach";

    /// <summary>Deportista, incluido menor de edad (común).</summary>
    public const string Player = "player";

    /// <summary>Tutor (común). Por sí solo no concede acceso: consulta la delegación en G1.</summary>
    public const string Tutor = "tutor";

    /// <summary>Socio (común).</summary>
    public const string Member = "member";

    /// <summary>Patrocinador (común).</summary>
    public const string Sponsor = "sponsor";

    /// <summary>Simpatizante (común).</summary>
    public const string Supporter = "supporter";

    /// <summary>Gestor deportivo. Rol de módulo asignado por G2.</summary>
    public const string SportsManager = "sports_manager";

    /// <summary>Personal de material y equipaciones. Rol de módulo asignado por G4.</summary>
    public const string KitStaff = "kit_staff";

    /// <summary>Personal de comunicación. Rol de módulo asignado por G4.</summary>
    public const string CommunicationsStaff = "communications_staff";

    /// <summary>Roles comunes de G1.</summary>
    public static IReadOnlyList<string> Common { get; } = [ClubAdmin, Coach, Player, Tutor, Member, Sponsor, Supporter];

    /// <summary>Roles de módulo que G1 serializa cuando su propietario los asigna.</summary>
    public static IReadOnlyList<string> Module { get; } = [SportsManager, KitStaff, CommunicationsStaff];

    /// <summary>Todos los códigos de rol conocidos.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Common, .. Module];
}
