namespace G1.Identity.Client;

/// <summary>
/// Códigos estables del catálogo de roles v1 de G1 (provisional, D-002).
/// </summary>
/// <remarks>
/// Los consumidores deben tratar cualquier código no listado como desconocido y no conceder nada por él.
/// </remarks>
public static class G1Roles
{
    /// <summary>Administrador del club.</summary>
    public const string ClubAdmin = "club_admin";

    /// <summary>Gestor deportivo; sus permisos de G2 los define G2.</summary>
    public const string SportsManager = "sports_manager";

    /// <summary>Entrenador de equipo o categoría.</summary>
    public const string Coach = "coach";

    /// <summary>Deportista, incluido menor de edad.</summary>
    public const string Player = "player";

    /// <summary>Tutor legal o familiar de un deportista.</summary>
    public const string Tutor = "tutor";

    /// <summary>Socio del club.</summary>
    public const string Member = "member";

    /// <summary>Patrocinador del club.</summary>
    public const string Sponsor = "sponsor";

    /// <summary>Simpatizante sin permisos de identidad.</summary>
    public const string Supporter = "supporter";

    /// <summary>Personal de material y equipaciones, coordinado con G4.</summary>
    public const string KitStaff = "kit_staff";

    /// <summary>Personal de comunicación, coordinado con G4.</summary>
    public const string CommunicationsStaff = "communications_staff";

    /// <summary>Todos los códigos de rol del catálogo v1.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ClubAdmin, SportsManager, Coach, Player, Tutor, Member, Sponsor, Supporter, KitStaff, CommunicationsStaff,
    ];
}
