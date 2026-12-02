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
    PersonaStatus Status,
    bool IsMinor,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Labels,
    TokenVariant TokenVariant = TokenVariant.Normal)
{
    public static readonly IReadOnlyList<string> AuthenticationMethods = ["mock_persona"];

    /// <summary>Fecha fija de consentimiento de los fixtures.</summary>
    public static readonly DateTimeOffset ConsentDate = new(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Permisos explícitos de G1. No se deducen de los roles.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Canales de contacto, incluidos los no verificados o sin consentimiento.</summary>
    public IReadOnlyList<PersonaChannel> Channels { get; init; } = [];

    /// <summary>Delegaciones activas como tutor.</summary>
    public IReadOnlyList<Delegation> Delegations { get; init; } = [];

    public bool CanAuthenticate => Status == PersonaStatus.Active;

    public bool PhoneVerified => Channels.Any(channel => channel.Type == "phone" && channel.Verified);

    /// <summary>Estado de verificación para G3: solo <c>active</c> o <c>inactive</c>.</summary>
    public string VerificationStatus => Status == PersonaStatus.Active ? IdentityStatuses.Active : IdentityStatuses.Inactive;

    public string StatusCode => Status switch
    {
        PersonaStatus.Active => "active",
        PersonaStatus.Inactive => "inactive",
        _ => "locked",
    };

    /// <summary>Canales verificados y consentidos para <c>club-notification</c>.</summary>
    public IReadOnlyList<ContactChannel> AuthorizedChannels =>
        Status == PersonaStatus.Active
            ? Channels.Where(channel => channel.Verified && channel.Consented)
                .Select(channel => new ContactChannel(channel.Type, channel.Address, true, ConsentDate))
                .ToList()
            : [];

    public Persona ToContract() => new(
        Key, UserId, DisplayName, Email, EmailVerified, PhoneVerified, StatusCode, VerificationStatus, IsMinor,
        Roles, Permissions, Channels, Delegations, AuthenticationMethods, Labels);

    public UserSummary ToSummary() => new(UserId, DisplayName, Roles, Status == PersonaStatus.Active);
}

/// <summary>
/// Conjunto de personas ficticias. Los <c>userId</c> son estables entre reinicios y resets.
/// </summary>
internal static class Personas
{
    public const string FixtureVersion = "2.0.0";

    private static PersonaChannel Mail(string address, bool verified = true, bool consented = true) => new("email", address, verified, consented);

    private static PersonaChannel Phone(string number, bool verified = true, bool consented = true) => new("phone", number, verified, consented);

    public static IReadOnlyList<MockPersona> All { get; } =
    [
        new("admin.club", "usr_01HXADMINCLUB", "Elena Administradora", "elena.admin@example.test", true, PersonaStatus.Active, false, [G1Roles.ClubAdmin], ["full-access"])
        {
            Permissions = [G1Permissions.UsersLookup, G1Permissions.UsersSummaryRead],
            Channels = [Mail("elena.admin@example.test")],
        },
        new("sports.manager", "usr_01HXSPORTSMANAGER", "Marta Gestora Deportiva", "marta.gestora@example.test", true, PersonaStatus.Active, false, [G1Roles.SportsManager], ["g2"])
        {
            Channels = [Mail("marta.gestora@example.test")],
        },
        new("coach.ana", "usr_01HXCOACHANA", "Ana Entrenadora", "ana.entrenadora@example.test", true, PersonaStatus.Active, false, [G1Roles.Coach], ["restricted-scope"])
        {
            Channels = [Mail("ana.entrenadora@example.test"), Phone("+34600000101")],
        },
        new("player.minor", "usr_01HXPLAYERMINOR", "Hugo Deportista Menor", "hugo.menor@example.test", true, PersonaStatus.Active, true, [G1Roles.Player], ["minor", "delegated-deportiva-socios"])
        {
            Channels = [Mail("hugo.menor@example.test", consented: false)],
        },
        new("player.minor-sport", "usr_01HXPLAYERMINORSPORT", "Lucía Deportista Menor", "lucia.menor@example.test", true, PersonaStatus.Active, true, [G1Roles.Player], ["minor", "delegated-deportiva"]),
        new("member.active", "usr_01HXMEMBERACTIVE", "Luis Socio", "luis.socio@example.test", true, PersonaStatus.Active, false, [G1Roles.Member], ["member", "contact-email-phone"])
        {
            Channels = [Mail("luis.socio@example.test"), Phone("+34600000201")],
        },
        new("member.phone-unverified", "usr_01HXMEMBERPHONE", "Carmen Socia", "carmen.socia@example.test", true, PersonaStatus.Active, false, [G1Roles.Member], ["phone-unverified", "contact-email-only"])
        {
            Channels = [Mail("carmen.socia@example.test"), Phone("+34600000202", verified: false)],
        },
        new("member.no-consent", "usr_01HXMEMBERNOCONSENT", "Raúl Socio Sin Consentimiento", "raul.socio@example.test", true, PersonaStatus.Active, false, [G1Roles.Member], ["no-consent"])
        {
            Channels = [Mail("raul.socio@example.test", consented: false), Phone("+34600000203", consented: false)],
        },
        new("tutor.familiar", "usr_01HXTUTORFAMILIAR", "Javier Tutor", "javier.tutor@example.test", true, PersonaStatus.Active, false, [G1Roles.Tutor, G1Roles.Member], ["tutor", "delegation"])
        {
            Channels = [Mail("javier.tutor@example.test"), Phone("+34600000301")],
            Delegations =
            [
                new("usr_01HXPLAYERMINOR", "active", [DelegationModules.Deportiva, DelegationModules.Socios]),
                new("usr_01HXPLAYERMINORSPORT", "active", [DelegationModules.Deportiva]),
            ],
        },
        new("tutor.no-delegation", "usr_01HXTUTORNODELEGATION", "Sara Tutora Sin Delegación", "sara.tutora@example.test", true, PersonaStatus.Active, false, [G1Roles.Tutor], ["tutor", "no-delegation"])
        {
            Channels = [Mail("sara.tutora@example.test")],
        },
        new("sponsor.acme", "usr_01HXSPONSORACME", "Patrocinios Acme", "patrocinio.acme@example.test", true, PersonaStatus.Active, false, [G1Roles.Sponsor], ["sponsor"])
        {
            Channels = [Mail("patrocinio.acme@example.test")],
        },
        new("supporter.fan", "usr_01HXSUPPORTERFAN", "Pablo Simpatizante", "pablo.fan@example.test", true, PersonaStatus.Active, false, [G1Roles.Supporter], ["supporter"])
        {
            Channels = [Mail("pablo.fan@example.test")],
        },
        new("kit.staff", "usr_01HXKITSTAFF", "Rosa Material", "rosa.material@example.test", true, PersonaStatus.Active, false, [G1Roles.KitStaff], ["g4"])
        {
            Channels = [Mail("rosa.material@example.test")],
        },
        new("comms.staff", "usr_01HXCOMMSSTAFF", "Diego Comunicación", "diego.comunicacion@example.test", true, PersonaStatus.Active, false, [G1Roles.CommunicationsStaff], ["g4"])
        {
            Channels = [Mail("diego.comunicacion@example.test")],
        },
        new("user.no-role", "usr_01HXNOROLE", "Usuario Sin Rol", "sin.rol@example.test", true, PersonaStatus.Active, false, [], ["no-role"]),
        new("user.unverified", "usr_01HXUNVERIFIED", "Usuario Sin Verificar", "sin.verificar@example.test", false, PersonaStatus.Active, false, [G1Roles.Member], ["unverified"])
        {
            Channels = [Mail("sin.verificar@example.test", verified: false)],
        },
        new("user.inactive", "usr_01HXINACTIVE", "Usuario Inactivo", "inactivo@example.test", true, PersonaStatus.Inactive, false, [G1Roles.Member], ["inactive"])
        {
            Channels = [Mail("inactivo@example.test")],
        },
        new("user.locked", "usr_01HXLOCKED", "Usuario Bloqueado", "bloqueado@example.test", true, PersonaStatus.Locked, false, [G1Roles.Member], ["locked", "inactive"]),
        new("token.expired", "usr_01HXTOKENEXPIRED", "Entrenador Token Caducado", "token.caducado@example.test", true, PersonaStatus.Active, false, [G1Roles.Coach], ["expired-token"], TokenVariant.Expired),
        new("token.revoked", "usr_01HXTOKENREVOKED", "Entrenador Token Revocado", "token.revocado@example.test", true, PersonaStatus.Active, false, [G1Roles.Coach], ["revoked-token"], TokenVariant.Revoked),
        new("token.wrong-audience", "usr_01HXTOKENWRONGAUD", "Entrenador Audiencia Incorrecta", "token.audiencia@example.test", true, PersonaStatus.Active, false, [G1Roles.Coach], ["wrong-audience"], TokenVariant.WrongAudience),
        new("token.invalid-signature", "usr_01HXTOKENBADSIGNATURE", "Entrenador Firma Inválida", "token.firma@example.test", true, PersonaStatus.Active, false, [G1Roles.Coach], ["invalid-signature"], TokenVariant.InvalidSignature),
    ];

    private static readonly Dictionary<string, MockPersona> ByKey = All.ToDictionary(persona => persona.Key, StringComparer.Ordinal);
    private static readonly Dictionary<string, MockPersona> ByUserId = All.ToDictionary(persona => persona.UserId, StringComparer.Ordinal);

    public static MockPersona? FindByKey(string? key) => key is not null && ByKey.TryGetValue(key, out var persona) ? persona : null;

    public static MockPersona? FindByUserId(string? userId) => userId is not null && ByUserId.TryGetValue(userId, out var persona) ? persona : null;
}
