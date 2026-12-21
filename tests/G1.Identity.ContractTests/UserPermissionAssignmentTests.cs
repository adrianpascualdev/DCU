using G1.Identity.Mock;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Pruebas de contrato e invariantes para <see cref="UserPermissionAssignment"/>,
    /// <see cref="IUserPermissionAssignmentService"/> y los fixtures de T084 y T085 (D-018, G1.md v1.1).
    /// </summary>
    public sealed class UserPermissionAssignmentTests
    {
        /// <summary>
        /// Verifica que el modelo de EF Core define la clave primaria, la relación con <see cref="MockPersona"/>
        /// y el índice único filtrado <c>"RevokedAtUtc" IS NULL</c> sobre (<c>UserId</c>, <c>PermissionCode</c>).
        /// </summary>
        [Fact]
        public void DbContextConfiguresUserPermissionAssignmentUniqueFilteredIndexAndRelationship()
        {
            var services = new ServiceCollection();
            services.AddIdentityPersistence($@"UserPermMeta_{Guid.NewGuid():N}");

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();

            var entity = dbContext.Model.FindEntityType(typeof(UserPermissionAssignment));
            Assert.NotNull(entity);
            Assert.Equal(nameof(UserPermissionAssignment.Id), entity.FindPrimaryKey()?.Properties.Single().Name);

            var uniqueIndex = entity.GetIndexes().SingleOrDefault(index =>
                index.Properties.Select(property => property.Name).SequenceEqual(
                    new[] { nameof(UserPermissionAssignment.UserId), nameof(UserPermissionAssignment.PermissionCode) },
                    StringComparer.Ordinal));

            Assert.NotNull(uniqueIndex);
            Assert.True(uniqueIndex.IsUnique);
            Assert.Equal(@"""RevokedAtUtc"" IS NULL", uniqueIndex.GetFilter());

            var foreignKey = Assert.Single(entity.GetForeignKeys());
            Assert.Equal(typeof(MockPersona), foreignKey.PrincipalEntityType.ClrType);
            Assert.Equal(nameof(MockPersona.UserId), foreignKey.PrincipalKey.Properties.Single().Name);
            Assert.Equal(nameof(UserPermissionAssignment.UserId), foreignKey.Properties.Single().Name);
        }

        /// <summary>
        /// Verifica que <see cref="IUserPermissionAssignmentService"/> consulta permisos directos,
        /// concede y revoca evitando duplicados activos, permite reconceder tras revocar
        /// y registra eventos <see cref="AuditEvent"/> sin datos sensibles.
        /// </summary>
        [Fact]
        public async Task ServiceGrantsPreventsActiveDuplicatesRevokesRegrantsAndAuditsWithoutSensitiveData()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddIdentityPersistence($@"UserPermService_{Guid.NewGuid():N}");

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
            await SeedData.EnsureSeedDataAsync(dbContext, cancellationToken);

            var service = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();

            Assert.Empty(await service.GetActivePermissionsAsync(@"usr_no_role", cancellationToken));
            Assert.False(await service.HasActivePermissionAsync(@"usr_no_role", Constants.Permissions.UserLookup, cancellationToken));

            var grantResult = await service.GrantAsync(
                @"usr_no_role",
                Constants.Permissions.UserLookup,
                @"usr_admin_club",
                @"corr-grant-001",
                cancellationToken);

            Assert.True(grantResult.Succeeded);
            Assert.Equal(UserPermissionMutationStatus.Granted, grantResult.Status);
            Assert.NotNull(grantResult.Assignment);
            Assert.StartsWith(@"asg_", grantResult.Assignment.Id, StringComparison.Ordinal);
            Assert.True(grantResult.Assignment.IsActive());
            Assert.NotNull(grantResult.AuditEvent);
            Assert.Equal(AuditEventType.PermissionGranted, grantResult.AuditEvent.Type);
            Assert.Equal(AuditEventResult.Success, grantResult.AuditEvent.Result);
            Assert.Equal(@"usr_admin_club", grantResult.AuditEvent.ActorId);
            Assert.Equal(@"usr_no_role", grantResult.AuditEvent.TargetId);
            Assert.Equal(@"corr-grant-001", grantResult.AuditEvent.CorrelationId);
            Assert.Equal(Constants.Permissions.UserLookup, grantResult.AuditEvent.Metadata[@"permissionCode"]);

            Assert.True(await service.HasActivePermissionAsync(@"usr_no_role", Constants.Permissions.UserLookup, cancellationToken));
            Assert.Equal(
                new[] { Constants.Permissions.UserLookup },
                await service.GetActivePermissionsAsync(@"usr_no_role", cancellationToken));

            // Intento duplicado activo con actor con correo: se rechaza, se audita y se sanitiza el actor.
            var duplicateResult = await service.GrantAsync(
                @"usr_no_role",
                Constants.Permissions.UserLookup,
                @"admin@mock.g1.com",
                @"corr-grant-dup-002",
                cancellationToken);

            Assert.False(duplicateResult.Succeeded);
            Assert.Equal(UserPermissionMutationStatus.AlreadyActive, duplicateResult.Status);
            Assert.NotNull(duplicateResult.AuditEvent);
            Assert.Equal(AuditEventResult.Denied, duplicateResult.AuditEvent.Result);
            Assert.Equal(@"unknown", duplicateResult.AuditEvent.ActorId);

            // Intento sobre usuario inexistente.
            var missingUserResult = await service.GrantAsync(
                @"usr_inexistente_001",
                Constants.Permissions.UserLookup,
                @"usr_admin_club",
                @"corr-grant-missing-003",
                cancellationToken);

            Assert.False(missingUserResult.Succeeded);
            Assert.Equal(UserPermissionMutationStatus.UserNotFound, missingUserResult.Status);

            // Revocación efectiva y auditable.
            var revokeResult = await service.RevokeAsync(
                @"usr_no_role",
                Constants.Permissions.UserLookup,
                @"usr_admin_club",
                @"corr-revoke-004",
                cancellationToken);

            Assert.True(revokeResult.Succeeded);
            Assert.Equal(UserPermissionMutationStatus.Revoked, revokeResult.Status);
            Assert.NotNull(revokeResult.Assignment);
            Assert.False(revokeResult.Assignment.IsActive());
            Assert.NotNull(revokeResult.Assignment.RevokedAtUtc);
            Assert.NotNull(revokeResult.AuditEvent);
            Assert.Equal(AuditEventType.PermissionRevoked, revokeResult.AuditEvent.Type);
            Assert.Equal(AuditEventResult.Success, revokeResult.AuditEvent.Result);

            Assert.Empty(await service.GetActivePermissionsAsync(@"usr_no_role", cancellationToken));

            // Segunda revocación sobre un permiso ya revocado devuelve NotFound.
            var secondRevoke = await service.RevokeAsync(
                @"usr_no_role",
                Constants.Permissions.UserLookup,
                @"usr_admin_club",
                @"corr-revoke-005",
                cancellationToken);

            Assert.False(secondRevoke.Succeeded);
            Assert.Equal(UserPermissionMutationStatus.NotFound, secondRevoke.Status);

            // Reconcesión tras revocación genera una nueva asignación activa conservando la revocada.
            var regrantResult = await service.GrantAsync(
                @"usr_no_role",
                Constants.Permissions.UserLookup,
                @"usr_admin_club",
                @"corr-regrant-006",
                cancellationToken);

            Assert.True(regrantResult.Succeeded);
            Assert.Equal(UserPermissionMutationStatus.Granted, regrantResult.Status);
            Assert.NotNull(regrantResult.Assignment);
            Assert.NotEqual(grantResult.Assignment.Id, regrantResult.Assignment.Id);

            var allForUser = await dbContext.UserPermissionAssignments
                .AsNoTracking()
                .Where(assignment => assignment.UserId == @"usr_no_role")
                .ToListAsync(cancellationToken);

            Assert.Equal(2, allForUser.Count);
            Assert.Equal(1, allForUser.Count(assignment => assignment.IsActive()));
            Assert.Equal(1, allForUser.Count(assignment => !assignment.IsActive()));

            var auditEvents = await dbContext.AuditEvents
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            Assert.Equal(6, auditEvents.Count);
            Assert.All(auditEvents, entry =>
            {
                Assert.DoesNotContain(@"@", entry.ActorId ?? String.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain(@"@", entry.TargetId ?? String.Empty, StringComparison.Ordinal);
            });
        }

        /// <summary>
        /// Verifica que <see cref="SeedData.EnsureSeedDataAsync"/> siembra explícitamente
        /// <see cref="UserPermissionAssignment"/>, <see cref="ContactChannelConsent"/> y
        /// <see cref="GuardianDelegation"/> de forma determinista e idempotente sin depender de <see cref="RolePermission"/>.
        /// </summary>
        [Fact]
        public async Task SeedDataExplicitlySeedsDirectPermissionsChannelsAndDelegationsIdempotently()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var services = new ServiceCollection();
            services.AddIdentityPersistence($@"SeedV2Data_{Guid.NewGuid():N}");

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);

            await SeedData.EnsureSeedDataAsync(dbContext, cancellationToken);
            await SeedData.EnsureSeedDataAsync(dbContext, cancellationToken);

            var directAssignments = await dbContext.UserPermissionAssignments
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            Assert.Equal(6, directAssignments.Count);
            Assert.All(directAssignments, assignment => Assert.True(assignment.IsActive()));

            var channels = await dbContext.ContactChannelConsents
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            Assert.Equal(18, channels.Count);
            Assert.All(channels, channel => Assert.Equal(@"club-notification", channel.Purpose));

            var memberActiveChannels = channels
                .Where(channel => channel.UserId == @"usr_member_active")
                .OrderBy(channel => channel.Type, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(2, memberActiveChannels.Count);
            Assert.True(memberActiveChannels[0].IsAuthorizedForPurpose(@"club-notification"));
            Assert.Equal(@"email", memberActiveChannels[0].Type);
            Assert.True(memberActiveChannels[1].IsAuthorizedForPurpose(@"club-notification"));
            Assert.Equal(@"phone", memberActiveChannels[1].Type);
            Assert.Equal(@"+34600000201", memberActiveChannels[1].Address);

            var unverifiedPhoneChannel = channels.Single(
                channel => channel.UserId == @"usr_member_unverified_phone" && channel.Type == @"phone");
            Assert.False(unverifiedPhoneChannel.Verified);
            Assert.False(unverifiedPhoneChannel.IsAuthorizedForPurpose(@"club-notification"));

            var unconsentedSponsorChannel = channels.Single(
                channel => channel.UserId == @"usr_sponsor_acme" && channel.Type == @"email");
            Assert.True(unconsentedSponsorChannel.Verified);
            Assert.Null(unconsentedSponsorChannel.ConsentedAtUtc);
            Assert.False(unconsentedSponsorChannel.IsAuthorizedForPurpose(@"club-notification"));

            var minorChannel = channels.Single(
                channel => channel.UserId == @"usr_player_minor" && channel.Type == @"email");
            Assert.Equal(@"usr_tutor_familiar", minorChannel.GuardianUserId);
            Assert.True(minorChannel.IsAuthorizedForPurpose(@"club-notification"));

            var delegation = Assert.Single(await dbContext.GuardianDelegations.AsNoTracking().ToListAsync(cancellationToken));
            Assert.Equal(@"usr_tutor_familiar", delegation.GuardianUserId);
            Assert.Equal(@"usr_player_minor", delegation.SubjectUserId);
            Assert.Equal(@"active", delegation.Status);
            Assert.Equal(new[] { @"deportiva", @"socios" }, delegation.Modules);
            Assert.True(delegation.IsActive(DateTimeOffset.UtcNow));

            var inactivePersona = await dbContext.MockPersonas
                .AsNoTracking()
                .SingleAsync(persona => persona.UserId == @"usr_inactive", cancellationToken);
            var activePersona = await dbContext.MockPersonas
                .AsNoTracking()
                .SingleAsync(persona => persona.UserId == @"usr_member_active", cancellationToken);
            Assert.Equal(@"inactive", inactivePersona.GetVerificationStatus());
            Assert.Equal(@"active", activePersona.GetVerificationStatus());
        }
    }
}
