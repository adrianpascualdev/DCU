using G1.Identity.Mock.Accounts;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace G1.Identity.Mock.Fixtures
{
    /// <summary>
    /// Semilla determinista e idempotente de datos para el mock de identidad.
    /// </summary>
    public static class SeedData
    {
        private const string CatalogVersion = @"v1.0.0-provisional";
        private const string FixtureVersion = @"v1.0.0";
        private const string EmailChannelType = @"email";
        private const string PhoneChannelType = @"phone";
        private const string ClubNotificationPurpose = @"club-notification";
        private const string ActiveDelegationStatus = @"active";
        private const string DeportivaModule = @"deportiva";
        private const string SociosModule = @"socios";

        private static readonly DateTimeOffset DefaultSeedTimestampUtc =
            new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);

        /// <summary>
        /// Asegura que los datos base estén presentes en la base de datos de forma idempotente.
        /// </summary>
        /// <param name="context">El contexto de base de datos.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Una tarea que representa la operación asíncrona.</returns>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="context"/> es nulo.</exception>
        public static Task EnsureSeedDataAsync(G1IdentityDbContext context, CancellationToken cancellationToken)
        {
            return EnsureSeedDataAsync(context, environment: null, cancellationToken);
        }

        /// <summary>
        /// Asegura que los datos base estén presentes solo en entornos de desarrollo o pruebas.
        /// </summary>
        /// <param name="context">El contexto de base de datos.</param>
        /// <param name="environment">
        /// Entorno del host. Si se indica y no es Development ni Testing, no se siembra ningún dato.
        /// </param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Una tarea que representa la operación asíncrona.</returns>
        /// <exception cref="ArgumentNullException">Se produce cuando <paramref name="context"/> es nulo.</exception>
        public static async Task EnsureSeedDataAsync(
            G1IdentityDbContext context,
            IHostEnvironment? environment,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);

            if (environment is not null
                && !environment.IsDevelopment()
                && !environment.IsEnvironment(Constants.Environments.Testing))
            {
                return;
            }

            await SeedRolesAsync(context, cancellationToken);
            await SeedPermissionsAsync(context, cancellationToken);
            await SeedRolePermissionsAsync(context, cancellationToken);
            await SeedPersonasAsync(context, cancellationToken);
            await SeedUserPermissionAssignmentsAsync(context, cancellationToken);
            await SeedContactChannelConsentsAsync(context, cancellationToken);
            await SeedGuardianDelegationsAsync(context, cancellationToken);

            await context.SaveChangesAsync(cancellationToken);
        }

        private static async Task SeedRolesAsync(G1IdentityDbContext context, CancellationToken cancellationToken)
        {
            if (await context.Roles.AnyAsync(cancellationToken))
            {
                return;
            }

            var roles = new List<Role>
            {
                new Role { Code = Constants.Roles.ClubAdmin, Label = @"Administrador del Club", Description = @"Acceso total a la configuración del club.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.SportsManager, Label = @"Gestor Deportivo", Description = @"Gestión de secciones y competiciones.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.Coach, Label = @"Entrenador", Description = @"Gestión de entrenamientos y convocatorias.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.Player, Label = @"Jugador", Description = @"Acceso a ficha deportiva y horarios.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.Tutor, Label = @"Tutor/Familiar", Description = @"Gestión de menores a cargo.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.Member, Label = @"Socio", Description = @"Acceso a servicios del socio y votaciones.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.Sponsor, Label = @"Patrocinador", Description = @"Acceso a portal de patrocinadores.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.Supporter, Label = @"Simpatizante", Description = @"Acceso a contenidos exclusivos y tienda.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.KitStaff, Label = @"Responsable de Material", Description = @"Gestión de inventario y equipaciones.", Assignable = true, CatalogVersion = CatalogVersion },
                new Role { Code = Constants.Roles.CommunicationsStaff, Label = @"Responsable de Comunicaciones", Description = @"Gestión de noticias y redes sociales.", Assignable = true, CatalogVersion = CatalogVersion }
            };

            await context.Roles.AddRangeAsync(roles, cancellationToken);
        }

        private static async Task SeedPermissionsAsync(G1IdentityDbContext context, CancellationToken cancellationToken)
        {
            if (await context.Permissions.AnyAsync(cancellationToken))
            {
                return;
            }

            var permissions = new List<Permission>
            {
                new Permission { Code = Constants.Permissions.UserSummaryRead, Label = @"Ver resumen de usuarios", OwnerModule = @"G1", Description = @"Permite ver el nombre y estado de otros usuarios.", CatalogVersion = CatalogVersion },
                new Permission { Code = Constants.Permissions.UserLookup, Label = @"Buscar usuarios", OwnerModule = @"G1", Description = @"Permite buscar usuarios por su identificador único.", CatalogVersion = CatalogVersion },
                new Permission { Code = Constants.Permissions.IdentityAdmin, Label = @"Administración de identidad", OwnerModule = @"G1", Description = @"Acceso total a la gestión de usuarios y seguridad.", CatalogVersion = CatalogVersion }
            };

            await context.Permissions.AddRangeAsync(permissions, cancellationToken);
        }

        private static async Task SeedRolePermissionsAsync(G1IdentityDbContext context, CancellationToken cancellationToken)
        {
            if (await context.RolePermissions.AnyAsync(cancellationToken))
            {
                return;
            }

            var matrix = new List<RolePermission>
            {
                // club_admin
                new RolePermission { RoleCode = Constants.Roles.ClubAdmin, PermissionCode = Constants.Permissions.UserSummaryRead, Granted = true },
                new RolePermission { RoleCode = Constants.Roles.ClubAdmin, PermissionCode = Constants.Permissions.UserLookup, Granted = true },
                new RolePermission { RoleCode = Constants.Roles.ClubAdmin, PermissionCode = Constants.Permissions.IdentityAdmin, Granted = true },

                // sports_manager
                new RolePermission { RoleCode = Constants.Roles.SportsManager, PermissionCode = Constants.Permissions.UserSummaryRead, Granted = true },
                new RolePermission { RoleCode = Constants.Roles.SportsManager, PermissionCode = Constants.Permissions.UserLookup, Granted = true },

                // communications_staff
                new RolePermission { RoleCode = Constants.Roles.CommunicationsStaff, PermissionCode = Constants.Permissions.UserLookup, Granted = true }
            };

            await context.RolePermissions.AddRangeAsync(matrix, cancellationToken);
        }

        private static async Task SeedPersonasAsync(G1IdentityDbContext context, CancellationToken cancellationToken)
        {
            // Las cuentas registradas no cuentan como fixtures: no deben impedir que se restauren.
            if (await context.MockPersonas.AnyAsync(
                    persona => persona.FixtureVersion != LocalAccount.ProfileMarker,
                    cancellationToken))
            {
                return;
            }

            var personas = new List<(MockPersona Persona, string? RoleCode)>
            {
                (new MockPersona { Key = @"admin.club", UserId = @"usr_admin_club", DisplayName = @"Admin G1", Email = @"admin@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.ClubAdmin),
                (new MockPersona { Key = @"sports.manager", UserId = @"usr_sports_manager", DisplayName = @"Gestor Deportivo", Email = @"sports@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.SportsManager),
                (new MockPersona { Key = @"coach.ana", UserId = @"usr_coach_ana", DisplayName = @"Ana Entrenadora", Email = @"ana.coach@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Coach),
                (new MockPersona { Key = @"player.minor", UserId = @"usr_player_minor", DisplayName = @"Jugador Menor", Email = @"minor@mock.g1.com", EmailVerified = true, PhoneVerified = true, IsMinor = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" }, Labels = { @"minor" } }, Constants.Roles.Player),
                (new MockPersona { Key = @"player.adult", UserId = @"usr_player_adult", DisplayName = @"Jugador Adulto", Email = @"adult@mock.g1.com", EmailVerified = true, PhoneVerified = true, IsMinor = false, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Player),
                (new MockPersona { Key = @"member.active", UserId = @"usr_member_active", DisplayName = @"Socio Activo", Email = @"member@mock.g1.com", EmailVerified = true, Phone = @"+34600000201", PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"member.phone-unverified", UserId = @"usr_member_unverified_phone", DisplayName = @"Socio Teléfono Pendiente", Email = @"unverified.phone@mock.g1.com", EmailVerified = true, PhoneVerified = false, Phone = @"+34600000001", FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" }, Labels = { @"unverified" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"member.senior", UserId = @"usr_member_senior", DisplayName = @"Socio Mayor", Email = @"senior@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"member.adult", UserId = @"usr_member_adult", DisplayName = @"Socio Adulto", Email = @"member.adult@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"member.young", UserId = @"usr_member_young", DisplayName = @"Socio Joven", Email = @"young@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"tutor.member", UserId = @"usr_tutor_member", DisplayName = @"Tutor Socio", Email = @"tutor.member@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Tutor),
                (new MockPersona { Key = @"sponsor.member", UserId = @"usr_sponsor_member", DisplayName = @"Patrocinador Socio", Email = @"sponsor.member@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Sponsor),
                (new MockPersona { Key = @"tutor.familiar", UserId = @"usr_tutor_familiar", DisplayName = @"Tutor Familiar", Email = @"tutor@mock.g1.com", EmailVerified = true, Phone = @"+34600000202", PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Tutor),
                (new MockPersona { Key = @"sponsor.acme", UserId = @"usr_sponsor_acme", DisplayName = @"Patrocinios ACME", Email = @"sponsor@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Sponsor),
                (new MockPersona { Key = @"supporter.fan", UserId = @"usr_supporter_fan", DisplayName = @"Simpatizante Fan", Email = @"fan@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Supporter),
                (new MockPersona { Key = @"kit.staff", UserId = @"usr_kit_staff", DisplayName = @"Encargado Material", Email = @"kit@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.KitStaff),
                (new MockPersona { Key = @"comms.staff", UserId = @"usr_comms_staff", DisplayName = @"Prensa Club", Email = @"comms@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.CommunicationsStaff),
                (new MockPersona { Key = @"user.no-role", UserId = @"usr_no_role", DisplayName = @"Usuario Sin Rol", Email = @"no.role@mock.g1.com", EmailVerified = true, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, null),
                (new MockPersona { Key = @"user.unverified", UserId = @"usr_unverified_email", DisplayName = @"Usuario Email Pendiente", Email = @"unverified.email@mock.g1.com", EmailVerified = false, PhoneVerified = true, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" }, Labels = { @"unverified" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"user.inactive", UserId = @"usr_inactive", DisplayName = @"Usuario Inactivo", Email = @"inactive@mock.g1.com", EmailVerified = true, PhoneVerified = true, Status = PersonaStatus.Inactive, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Member),
                (new MockPersona { Key = @"user.locked", UserId = @"usr_locked", DisplayName = @"Usuario Bloqueado", Email = @"locked@mock.g1.com", EmailVerified = true, PhoneVerified = true, Status = PersonaStatus.Locked, FixtureVersion = FixtureVersion, AuthenticationMethods = { @"pwd", @"mock_persona" } }, Constants.Roles.Member)
            };

            foreach (var item in personas)
            {
                await context.MockPersonas.AddAsync(item.Persona, cancellationToken);

                if (item.RoleCode is not null)
                {
                    var assignment = new RoleAssignment
                    {
                        AssignmentId = $@"asg_{item.Persona.UserId}_{item.RoleCode}",
                        UserId = item.Persona.UserId,
                        RoleCode = item.RoleCode,
                        GrantedBy = @"system",
                        GrantedAt = DefaultSeedTimestampUtc,
                        Reason = @"Seeding inicial del mock",
                    };
                    await context.RoleAssignments.AddAsync(assignment, cancellationToken);
                }
            }

            // Personas con un segundo rol: el tutor y el patrocinador que también son socios (escenarios de G3).
            var additionalRoles = new List<(string UserId, string RoleCode)>
            {
                (@"usr_tutor_member", Constants.Roles.Member),
                (@"usr_sponsor_member", Constants.Roles.Member),
            };

            foreach (var (userId, roleCode) in additionalRoles)
            {
                await context.RoleAssignments.AddAsync(
                    new RoleAssignment
                    {
                        AssignmentId = $@"asg_{userId}_{roleCode}",
                        UserId = userId,
                        RoleCode = roleCode,
                        GrantedBy = @"system",
                        GrantedAt = DefaultSeedTimestampUtc,
                        Reason = @"Seeding inicial del mock",
                    },
                    cancellationToken);
            }
        }

        private static async Task SeedUserPermissionAssignmentsAsync(
            G1IdentityDbContext context,
            CancellationToken cancellationToken)
        {
            if (await context.UserPermissionAssignments.AnyAsync(
                    item => !context.MockPersonas.Any(persona =>
                        persona.UserId == item.UserId && persona.FixtureVersion == LocalAccount.ProfileMarker),
                    cancellationToken))
            {
                return;
            }

            // Concesiones directas explícitas (D-018): nunca se derivan desde RolePermission ni RoleAssignment.
            var directAssignments = new List<UserPermissionAssignment>
            {
                new UserPermissionAssignment
                {
                    Id = @"asg_perm_usr_admin_club_summary_read",
                    UserId = @"usr_admin_club",
                    PermissionCode = Constants.Permissions.UserSummaryRead,
                    AssignedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new UserPermissionAssignment
                {
                    Id = @"asg_perm_usr_admin_club_lookup",
                    UserId = @"usr_admin_club",
                    PermissionCode = Constants.Permissions.UserLookup,
                    AssignedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new UserPermissionAssignment
                {
                    Id = @"asg_perm_usr_admin_club_admin",
                    UserId = @"usr_admin_club",
                    PermissionCode = Constants.Permissions.IdentityAdmin,
                    AssignedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new UserPermissionAssignment
                {
                    Id = @"asg_perm_usr_sports_manager_summary_read",
                    UserId = @"usr_sports_manager",
                    PermissionCode = Constants.Permissions.UserSummaryRead,
                    AssignedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new UserPermissionAssignment
                {
                    Id = @"asg_perm_usr_sports_manager_lookup",
                    UserId = @"usr_sports_manager",
                    PermissionCode = Constants.Permissions.UserLookup,
                    AssignedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new UserPermissionAssignment
                {
                    Id = @"asg_perm_usr_comms_staff_lookup",
                    UserId = @"usr_comms_staff",
                    PermissionCode = Constants.Permissions.UserLookup,
                    AssignedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
            };

            await context.UserPermissionAssignments.AddRangeAsync(directAssignments, cancellationToken);
        }

        private static async Task SeedContactChannelConsentsAsync(
            G1IdentityDbContext context,
            CancellationToken cancellationToken)
        {
            if (await context.ContactChannelConsents.AnyAsync(
                    item => !context.MockPersonas.Any(persona =>
                        persona.UserId == item.UserId && persona.FixtureVersion == LocalAccount.ProfileMarker),
                    cancellationToken))
            {
                return;
            }

            // Canales para club-notification cubriendo verificados+consentidos, no verificados, no consentidos, menor con tutor e inactivos.
            var channels = new List<ContactChannelConsent>
            {
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_admin_club_email",
                    UserId = @"usr_admin_club",
                    Type = EmailChannelType,
                    Address = @"admin@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_sports_manager_email",
                    UserId = @"usr_sports_manager",
                    Type = EmailChannelType,
                    Address = @"sports@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_coach_ana_email",
                    UserId = @"usr_coach_ana",
                    Type = EmailChannelType,
                    Address = @"ana.coach@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_player_minor_email",
                    UserId = @"usr_player_minor",
                    Type = EmailChannelType,
                    Address = @"minor@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                    GuardianUserId = @"usr_tutor_familiar",
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_player_adult_email",
                    UserId = @"usr_player_adult",
                    Type = EmailChannelType,
                    Address = @"adult@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_senior_email",
                    UserId = @"usr_member_senior",
                    Type = EmailChannelType,
                    Address = @"senior@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_adult_email",
                    UserId = @"usr_member_adult",
                    Type = EmailChannelType,
                    Address = @"member.adult@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_young_email",
                    UserId = @"usr_member_young",
                    Type = EmailChannelType,
                    Address = @"young@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_tutor_member_email",
                    UserId = @"usr_tutor_member",
                    Type = EmailChannelType,
                    Address = @"tutor.member@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_sponsor_member_email",
                    UserId = @"usr_sponsor_member",
                    Type = EmailChannelType,
                    Address = @"sponsor.member@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_active_email",
                    UserId = @"usr_member_active",
                    Type = EmailChannelType,
                    Address = @"member@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_active_phone",
                    UserId = @"usr_member_active",
                    Type = PhoneChannelType,
                    Address = @"+34600000201",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_unverified_phone_email",
                    UserId = @"usr_member_unverified_phone",
                    Type = EmailChannelType,
                    Address = @"unverified.phone@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_member_unverified_phone_phone",
                    UserId = @"usr_member_unverified_phone",
                    Type = PhoneChannelType,
                    Address = @"+34600000001",
                    Verified = false,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_tutor_familiar_email",
                    UserId = @"usr_tutor_familiar",
                    Type = EmailChannelType,
                    Address = @"tutor@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_tutor_familiar_phone",
                    UserId = @"usr_tutor_familiar",
                    Type = PhoneChannelType,
                    Address = @"+34600000202",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_sponsor_acme_email",
                    UserId = @"usr_sponsor_acme",
                    Type = EmailChannelType,
                    Address = @"sponsor@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = null,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_supporter_fan_email",
                    UserId = @"usr_supporter_fan",
                    Type = EmailChannelType,
                    Address = @"fan@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = null,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_kit_staff_email",
                    UserId = @"usr_kit_staff",
                    Type = EmailChannelType,
                    Address = @"kit@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_comms_staff_email",
                    UserId = @"usr_comms_staff",
                    Type = EmailChannelType,
                    Address = @"comms@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_no_role_email",
                    UserId = @"usr_no_role",
                    Type = EmailChannelType,
                    Address = @"no.role@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = null,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_unverified_email_email",
                    UserId = @"usr_unverified_email",
                    Type = EmailChannelType,
                    Address = @"unverified.email@mock.g1.com",
                    Verified = false,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = null,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_inactive_email",
                    UserId = @"usr_inactive",
                    Type = EmailChannelType,
                    Address = @"inactive@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
                new ContactChannelConsent
                {
                    Id = @"asg_chn_usr_locked_email",
                    UserId = @"usr_locked",
                    Type = EmailChannelType,
                    Address = @"locked@mock.g1.com",
                    Verified = true,
                    Purpose = ClubNotificationPurpose,
                    ConsentedAtUtc = DefaultSeedTimestampUtc,
                    RevokedAtUtc = null,
                },
            };

            await context.ContactChannelConsents.AddRangeAsync(channels, cancellationToken);
        }

        private static async Task SeedGuardianDelegationsAsync(
            G1IdentityDbContext context,
            CancellationToken cancellationToken)
        {
            if (await context.GuardianDelegations.AnyAsync(cancellationToken))
            {
                return;
            }

            var delegations = new List<GuardianDelegation>
            {
                new GuardianDelegation
                {
                    Id = @"asg_del_usr_tutor_familiar_usr_player_minor",
                    GuardianUserId = @"usr_tutor_familiar",
                    SubjectUserId = @"usr_player_minor",
                    Status = ActiveDelegationStatus,
                    Modules = new List<string> { DeportivaModule, SociosModule },
                    ValidFromUtc = DefaultSeedTimestampUtc,
                    ValidUntilUtc = null,
                    RevokedAtUtc = null,
                },
            };

            await context.GuardianDelegations.AddRangeAsync(delegations, cancellationToken);
        }
    }
}
