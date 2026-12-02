using G1.Identity.Client;
using G1.Identity.Client.Models;

namespace G1.Identity.Mock.Fixtures;

/// <summary>Estado de la cuenta de una persona.</summary>
internal enum PersonaStatus
{
    Active,
    Inactive,
    Locked,
}

/// <summary>Variante del access token que recibe la persona para probar la validación de los consumidores.</summary>
internal enum TokenVariant
{
    Normal,
    Expired,
    Revoked,
    WrongAudience,
    InvalidSignature,
}

/// <summary>Persona ficticia determinista del mock.</summary>
internal sealed record MockPersona(
    string Key,
    string UserId,
    string DisplayName,
    string Email,
    bool EmailVerified,
    bool PhoneVerified,
    PersonaStatus Status,
    bool IsMinor,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Labels,
    TokenVariant TokenVariant = TokenVariant.Normal)
{
    public static readonly IReadOnlyList<string> AuthenticationMethods = ["mock_persona"];

    public bool CanAuthenticate => Status == PersonaStatus.Active;

    /// <summary>Permisos efectivos: matriz del catálogo; con el correo sin verificar no se concede ninguno.</summary>
    public IReadOnlyList<string> Permissions => EmailVerified ? Catalog.PermissionsFor(Roles) : [];

    public string StatusCode => Status switch
    {
        PersonaStatus.Active => "active",
        PersonaStatus.Inactive => "inactive",
        _ => "locked",
    };

    public Persona ToContract() => new(
        Key, UserId, DisplayName, Email, EmailVerified, PhoneVerified, StatusCode, IsMinor,
        Roles, Permissions, AuthenticationMethods, Labels);

    public UserSummary ToSummary() => new(UserId, DisplayName, Roles, Status == PersonaStatus.Active);
}

/// <summary>
/// Conjunto de personas ficticias (spec 5.5). Los <c>userId</c> son estables entre reinicios y resets.
/// </summary>
internal static class Personas
{
    public const string FixtureVersion = "1.0.0";

    public static IReadOnlyList<MockPersona> All { get; } =
    [
        new("admin.club", "usr_01HXADMINCLUB", "Elena Administradora", "elena.admin@example.test", true, true, PersonaStatus.Active, false, [G1Roles.ClubAdmin], ["full-access"]),
        new("sports.manager", "usr_01HXSPORTSMANAGER", "Marta Gestora Deportiva", "marta.gestora@example.test", true, true, PersonaStatus.Active, false, [G1Roles.SportsManager], ["g2"]),
        new("coach.ana", "usr_01HXCOACHANA", "Ana Entrenadora", "ana.entrenadora@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Coach], ["restricted-scope"]),
        new("player.minor", "usr_01HXPLAYERMINOR", "Hugo Deportista Menor", "hugo.menor@example.test", true, false, PersonaStatus.Active, true, [G1Roles.Player], ["minor"]),
        new("member.active", "usr_01HXMEMBERACTIVE", "Luis Socio", "luis.socio@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Member], ["member"]),
        new("member.phone-unverified", "usr_01HXMEMBERPHONE", "Carmen Socia", "carmen.socia@example.test", true, false, PersonaStatus.Active, false, [G1Roles.Member], ["phone-unverified"]),
        new("tutor.familiar", "usr_01HXTUTORFAMILIAR", "Javier Tutor", "javier.tutor@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Tutor], ["tutor-of:usr_01HXPLAYERMINOR"]),
        new("sponsor.acme", "usr_01HXSPONSORACME", "Patrocinios Acme", "patrocinio.acme@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Sponsor], ["sponsor"]),
        new("supporter.fan", "usr_01HXSUPPORTERFAN", "Pablo Simpatizante", "pablo.fan@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Supporter], ["supporter"]),
        new("kit.staff", "usr_01HXKITSTAFF", "Rosa Material", "rosa.material@example.test", true, true, PersonaStatus.Active, false, [G1Roles.KitStaff], ["g4"]),
        new("comms.staff", "usr_01HXCOMMSSTAFF", "Diego Comunicación", "diego.comunicacion@example.test", true, true, PersonaStatus.Active, false, [G1Roles.CommunicationsStaff], ["g4"]),
        new("user.no-role", "usr_01HXNOROLE", "Usuario Sin Rol", "sin.rol@example.test", true, true, PersonaStatus.Active, false, [], ["no-role"]),
        new("user.unverified", "usr_01HXUNVERIFIED", "Usuario Sin Verificar", "sin.verificar@example.test", false, false, PersonaStatus.Active, false, [G1Roles.Member], ["unverified"]),
        new("user.inactive", "usr_01HXINACTIVE", "Usuario Inactivo", "inactivo@example.test", true, true, PersonaStatus.Inactive, false, [G1Roles.Member], ["inactive"]),
        new("user.locked", "usr_01HXLOCKED", "Usuario Bloqueado", "bloqueado@example.test", true, true, PersonaStatus.Locked, false, [G1Roles.Member], ["locked"]),
        new("token.expired", "usr_01HXTOKENEXPIRED", "Entrenador Token Caducado", "token.caducado@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Coach], ["expired-token"], TokenVariant.Expired),
        new("token.revoked", "usr_01HXTOKENREVOKED", "Entrenador Token Revocado", "token.revocado@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Coach], ["revoked-token"], TokenVariant.Revoked),
        new("token.wrong-audience", "usr_01HXTOKENWRONGAUD", "Entrenador Audiencia Incorrecta", "token.audiencia@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Coach], ["wrong-audience"], TokenVariant.WrongAudience),
        new("token.invalid-signature", "usr_01HXTOKENBADSIGNATURE", "Entrenador Firma Inválida", "token.firma@example.test", true, true, PersonaStatus.Active, false, [G1Roles.Coach], ["invalid-signature"], TokenVariant.InvalidSignature),
    ];

    private static readonly Dictionary<string, MockPersona> ByKey = All.ToDictionary(persona => persona.Key, StringComparer.Ordinal);
    private static readonly Dictionary<string, MockPersona> ByUserId = All.ToDictionary(persona => persona.UserId, StringComparer.Ordinal);

    public static MockPersona? FindByKey(string? key) => key is not null && ByKey.TryGetValue(key, out var persona) ? persona : null;

    public static MockPersona? FindByUserId(string? userId) => userId is not null && ByUserId.TryGetValue(userId, out var persona) ? persona : null;
}
