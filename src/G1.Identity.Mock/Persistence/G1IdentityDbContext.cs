using G1.Identity.Mock.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using G1.Identity.Mock.Persistence.Entities;

namespace G1.Identity.Mock.Persistence
{
    /// <summary>
    /// Contexto de base de datos para el mock de identidad.
    /// </summary>
    /// <remarks>
    /// Utiliza EF Core InMemory para propósitos académicos y de desarrollo (ADR-0002).
    /// Los datos son volátiles y se pierden al reiniciar el proceso.
    /// </remarks>
    public sealed class G1IdentityDbContext : DbContext
    {
        /// <summary>
        /// Inicializa una nueva instancia de la clase <see cref="G1IdentityDbContext"/>.
        /// </summary>
        /// <param name="options">Las opciones para configurar el contexto.</param>
        public G1IdentityDbContext(DbContextOptions<G1IdentityDbContext> options)
            : base(options)
        {
        }

        /// <summary>
        /// Personas del mock.
        /// </summary>
        public DbSet<MockPersona> MockPersonas { get; set; } = null!;

        /// <summary>
        /// Roles del catálogo.
        /// </summary>
        public DbSet<Role> Roles { get; set; } = null!;

        /// <summary>
        /// Permisos de G1.
        /// </summary>
        public DbSet<Permission> Permissions { get; set; } = null!;

        /// <summary>
        /// Matriz rol-permiso.
        /// </summary>
        public DbSet<RolePermission> RolePermissions { get; set; } = null!;

        /// <summary>
        /// Asignaciones de roles a personas.
        /// </summary>
        public DbSet<RoleAssignment> RoleAssignments { get; set; } = null!;

        /// <summary>
        /// Asignaciones directas de permisos a personas (D-018).
        /// </summary>
        public DbSet<UserPermissionAssignment> UserPermissionAssignments { get; set; } = null!;

        /// <summary>
        /// Canales de contacto y consentimientos por propósito (G1.md v1.1, D-021).
        /// </summary>
        public DbSet<ContactChannelConsent> ContactChannelConsents { get; set; } = null!;

        /// <summary>
        /// Delegaciones tutor-menor para los contratos intergrupales (G1.md v1.1).
        /// </summary>
        public DbSet<GuardianDelegation> GuardianDelegations { get; set; } = null!;

        /// <summary>
        /// Sesiones activas e históricas.
        /// </summary>
        public DbSet<Session> Sessions { get; set; } = null!;

        /// <summary>
        /// Vínculos entre tokens y sesiones.
        /// </summary>
        public DbSet<SessionToken> SessionTokens { get; set; } = null!;

        /// <summary>
        /// Eventos de auditoría de seguridad.
        /// </summary>
        public DbSet<AuditEvent> AuditEvents { get; set; } = null!;

        /// <summary>
        /// Instantáneas del catálogo versionado.
        /// </summary>
        public DbSet<CatalogSnapshot> CatalogSnapshots { get; set; } = null!;

        /// <inheritdoc />
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Registrar las entidades de OpenIddict (requiere OpenIddict.EntityFrameworkCore)
            modelBuilder.UseOpenIddict();

            // Credenciales de las cuentas locales (fase B); el perfil está en MockPersona.
            modelBuilder.Entity<LocalAccount>(entity =>
            {
                entity.ToTable("LocalAccounts");
                entity.HasIndex(e => e.NormalizedUserName).IsUnique();
                entity.HasIndex(e => e.NormalizedEmail).IsUnique();
                entity.Property(e => e.ConcurrencyStamp).IsConcurrencyToken();
            });
            modelBuilder.Entity<IdentityUserClaim<string>>().ToTable("LocalAccountClaims");
            modelBuilder.Entity<IdentityUserLogin<string>>().ToTable("LocalAccountLogins")
                .HasKey(login => new { login.LoginProvider, login.ProviderKey });
            modelBuilder.Entity<IdentityUserToken<string>>().ToTable("LocalAccountTokens")
                .HasKey(token => new { token.UserId, token.LoginProvider, token.Name });

            // Configuración de MockPersona
            modelBuilder.Entity<MockPersona>(entity =>
            {
                entity.HasKey(e => e.Key);
                entity.HasIndex(e => e.Key).IsUnique();
                entity.HasIndex(e => e.UserId).IsUnique();
                entity.HasIndex(e => e.Email).IsUnique();

                entity.Property(e => e.UserId).IsRequired();
                entity.Property(e => e.Email).IsRequired();
                entity.Property(e => e.DisplayName).IsRequired();
                entity.Property(e => e.FixtureVersion).IsRequired();
            });

            // Configuración de Role
            modelBuilder.Entity<Role>(entity =>
            {
                entity.HasKey(e => e.Code);
                entity.Property(e => e.Code).IsRequired();
                entity.Property(e => e.Label).IsRequired();
                entity.Property(e => e.CatalogVersion).IsRequired();
            });

            // Configuración de Permission
            modelBuilder.Entity<Permission>(entity =>
            {
                entity.HasKey(e => e.Code);
                entity.Property(e => e.Code).IsRequired();
                entity.Property(e => e.Label).IsRequired();
                entity.Property(e => e.CatalogVersion).IsRequired();
            });

            // Configuración de RolePermission (clave compuesta)
            modelBuilder.Entity<RolePermission>(entity =>
            {
                entity.HasKey(e => new { e.RoleCode, e.PermissionCode });
            });

            // Configuración de RoleAssignment
            modelBuilder.Entity<RoleAssignment>(entity =>
            {
                entity.HasKey(e => e.AssignmentId);
                entity.Property(e => e.AssignmentId).IsRequired();
                entity.Property(e => e.UserId).IsRequired();
                entity.Property(e => e.RoleCode).IsRequired();
                entity.Property(e => e.GrantedBy).IsRequired();
                entity.Property(e => e.Reason).IsRequired();
            });

            // Configuración de UserPermissionAssignment (D-018, separado de RolePermission)
            modelBuilder.Entity<UserPermissionAssignment>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).IsRequired();
                entity.Property(e => e.UserId).IsRequired();
                entity.Property(e => e.PermissionCode).IsRequired();
                entity.Property(e => e.AssignedAtUtc).IsRequired();

                entity.HasOne<MockPersona>()
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .HasPrincipalKey(persona => persona.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(e => new { e.UserId, e.PermissionCode })
                    .IsUnique()
                    .HasFilter("\"RevokedAtUtc\" IS NULL");
            });

            // Configuración de ContactChannelConsent (G1.md v1.1, D-021)
            modelBuilder.Entity<ContactChannelConsent>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).IsRequired();
                entity.Property(e => e.UserId).IsRequired();
                entity.Property(e => e.Type).IsRequired();
                entity.Property(e => e.Address).IsRequired();
                entity.Property(e => e.Purpose).IsRequired();

                entity.HasOne<MockPersona>()
                    .WithMany()
                    .HasForeignKey(e => e.UserId)
                    .HasPrincipalKey(persona => persona.UserId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(e => new { e.UserId, e.Type, e.Purpose })
                    .IsUnique()
                    .HasFilter("\"RevokedAtUtc\" IS NULL");
            });

            // Configuración de GuardianDelegation (G1.md v1.1)
            modelBuilder.Entity<GuardianDelegation>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).IsRequired();
                entity.Property(e => e.GuardianUserId).IsRequired();
                entity.Property(e => e.SubjectUserId).IsRequired();
                entity.Property(e => e.Status).IsRequired();
                entity.Property(e => e.ValidFromUtc).IsRequired();

                entity.HasOne<MockPersona>()
                    .WithMany()
                    .HasForeignKey(e => e.GuardianUserId)
                    .HasPrincipalKey(persona => persona.UserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<MockPersona>()
                    .WithMany()
                    .HasForeignKey(e => e.SubjectUserId)
                    .HasPrincipalKey(persona => persona.UserId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(e => new { e.GuardianUserId, e.SubjectUserId })
                    .IsUnique()
                    .HasFilter("\"RevokedAtUtc\" IS NULL");
            });

            // Configuración de Session
            modelBuilder.Entity<Session>(entity =>
            {
                entity.HasKey(e => e.SessionId);
                entity.Property(e => e.SessionId).IsRequired();
                entity.Property(e => e.UserId).IsRequired();
                entity.Property(e => e.ClientId).IsRequired();
                entity.Property(e => e.DeviceLabel).IsRequired();
            });

            // Configuración de SessionToken
            modelBuilder.Entity<SessionToken>(entity =>
            {
                entity.HasKey(e => e.TokenId);
                entity.Property(e => e.TokenId).IsRequired();
                entity.Property(e => e.SessionId).IsRequired();
            });

            // Configuración de AuditEvent
            modelBuilder.Entity<AuditEvent>(entity =>
            {
                entity.HasKey(e => e.EventId);
                entity.Property(e => e.EventId).IsRequired();
                entity.Property(e => e.CorrelationId).IsRequired();
                entity.Ignore(e => e.Metadata);
            });

            // Configuración de CatalogSnapshot
            modelBuilder.Entity<CatalogSnapshot>(entity =>
            {
                entity.HasKey(e => e.CatalogVersion);
                entity.Property(e => e.CatalogVersion).IsRequired();
            });
        }
    }
}
