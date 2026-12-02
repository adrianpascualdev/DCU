using G1.Identity.Client;
using G1.Identity.Client.Models;

namespace G1.Identity.Mock.Fixtures;

/// <summary>
/// Catálogo de roles y permisos de G1 (acuerdo G1 v1.1). Los permisos no se deducen de los roles.
/// </summary>
internal static class Catalog
{
    public const string Version = "2.0.0";
    public const bool Provisional = false;

    private const string Common = "common";
    private const string Module = "module";

    public static RoleCatalog Roles { get; } = new(Version, Provisional,
    [
        new(G1Roles.ClubAdmin, "Administrador del club", "Administración del club. No recibe permisos deportivos implícitos.", Common, "G1"),
        new(G1Roles.Coach, "Entrenador", "Entrenador; los equipos asignados los resuelve G2.", Common, "G1"),
        new(G1Roles.Player, "Deportista", "Deportista, incluido menor de edad.", Common, "G1"),
        new(G1Roles.Tutor, "Tutor", "Tutor de un menor. Por sí solo no concede acceso: se consulta la delegación.", Common, "G1"),
        new(G1Roles.Member, "Socio", "Socio del club.", Common, "G1"),
        new(G1Roles.Sponsor, "Patrocinador", "Patrocinador del club.", Common, "G1"),
        new(G1Roles.Supporter, "Simpatizante", "Simpatizante del club.", Common, "G1"),
        new(G1Roles.SportsManager, "Gestor deportivo", "Rol de módulo asignado por G2; alcance deportivo global.", Module, "G2"),
        new(G1Roles.KitStaff, "Personal de material", "Rol de módulo asignado por G4.", Module, "G4"),
        new(G1Roles.CommunicationsStaff, "Personal de comunicación", "Rol de módulo asignado por G4.", Module, "G4"),
    ]);

    public static PermissionCatalog Permissions { get; } = new(Version, Provisional,
    [
        new(G1Permissions.UsersVerify, "Verificar identidad", "G1", "Comprobar si una identidad existe y está activa. Cliente de servicio g3-service."),
        new(G1Permissions.ContactsRead, "Leer contactos consentidos", "G1", "Obtener canales verificados y consentidos para club-notification. Cliente de servicio g4-service."),
        new(G1Permissions.UsersSummaryRead, "Leer resumen de usuarios", "G1", "Consultar el resumen mínimo de otro usuario. Uso interno de G1."),
        new(G1Permissions.UsersLookup, "Resolver usuarios por lote", "G1", "Resolver hasta 100 identificadores. Uso interno de G1."),
    ]);
}
