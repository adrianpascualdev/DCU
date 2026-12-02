using G1.Identity.Client;
using G1.Identity.Client.Models;

namespace G1.Identity.Mock.Fixtures;

/// <summary>
/// Catálogo provisional v1 de roles y permisos de G1 y matriz deny-by-default (spec 5.5, D-002).
/// </summary>
internal static class Catalog
{
    public const string Version = "1.0.0-provisional";
    public const bool Provisional = true;

    public static RoleCatalog Roles { get; } = new(Version, Provisional,
    [
        new(G1Roles.ClubAdmin, "Administrador del club", "Administración de identidad y configuración de G1.", true),
        new(G1Roles.SportsManager, "Gestor deportivo", "Coordinación deportiva; sus permisos de G2 los define G2.", true),
        new(G1Roles.Coach, "Entrenador", "Entrenador de equipo o categoría.", true),
        new(G1Roles.Player, "Deportista", "Deportista, incluido menor de edad.", true),
        new(G1Roles.Tutor, "Familia o tutor", "Tutor legal o familiar de un deportista.", true),
        new(G1Roles.Member, "Socio", "Socio del club.", true),
        new(G1Roles.Sponsor, "Patrocinador", "Patrocinador del club.", true),
        new(G1Roles.Supporter, "Simpatizante", "Simpatizante sin permisos de identidad.", true),
        new(G1Roles.KitStaff, "Personal de material", "Equipaciones y material, coordinado con G4.", true),
        new(G1Roles.CommunicationsStaff, "Personal de comunicación", "Comunicaciones, coordinado con G4.", true),
    ]);

    public static PermissionCatalog Permissions { get; } = new(Version, Provisional,
    [
        new(G1Permissions.UsersSummaryRead, "Leer resumen de usuarios", "G1", "Consultar el resumen mínimo de otro usuario."),
        new(G1Permissions.UsersLookup, "Resolver usuarios por lote", "G1", "Resolver hasta 100 identificadores por petición."),
        new(G1Permissions.Admin, "Administrar identidad", "G1", "Reservado para operaciones administrativas futuras; no habilita endpoints de la fase A."),
    ]);

    /// <summary>Matriz rol-permiso. Lo que no aparece se deniega.</summary>
    private static readonly Dictionary<string, string[]> Matrix = new(StringComparer.Ordinal)
    {
        [G1Roles.ClubAdmin] = [G1Permissions.UsersSummaryRead, G1Permissions.UsersLookup, G1Permissions.Admin],
        [G1Roles.SportsManager] = [G1Permissions.UsersSummaryRead, G1Permissions.UsersLookup],
        [G1Roles.CommunicationsStaff] = [G1Permissions.UsersLookup],
    };

    public static IReadOnlyList<string> PermissionsFor(IEnumerable<string> roles) =>
        roles
            .SelectMany(role => Matrix.TryGetValue(role, out var permissions) ? permissions : [])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
}
