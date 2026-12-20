using System.Security.Claims;
using G1.Identity.Mock;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Verifica que los claims emitibles se calculan desde las entidades persistidas.
    /// </summary>
    public sealed class ClaimsTransformationTests
    {
        /// <summary>
        /// Incluye roles, permisos y verificaciones efectivos en la fotografía de autorización.
        /// </summary>
        [Fact]
        public async Task CreateAsyncBuildsClaimsFromActivePersonaAndEffectiveAssignments()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var context = CreateContext();
            context.MockPersonas.Add(new MockPersona
            {
                Key = "coach.test",
                UserId = "usr_coach_test",
                DisplayName = "Entrenadora de prueba",
                Email = "coach.test@mock.g1.com",
                EmailVerified = true,
                PhoneVerified = false,
                FixtureVersion = "test",
            });
            context.RoleAssignments.AddRange(
                new RoleAssignment
                {
                    AssignmentId = "asg_coach",
                    UserId = "usr_coach_test",
                    RoleCode = Constants.Roles.Coach,
                    GrantedBy = "system",
                    GrantedAt = DateTimeOffset.UtcNow,
                    Reason = "Prueba",
                },
                new RoleAssignment
                {
                    AssignmentId = "asg_revoked",
                    UserId = "usr_coach_test",
                    RoleCode = Constants.Roles.ClubAdmin,
                    GrantedBy = "system",
                    GrantedAt = DateTimeOffset.UtcNow,
                    Reason = "Prueba",
                    RevokedAt = DateTimeOffset.UtcNow,
                });
            context.RolePermissions.AddRange(
                new RolePermission
                {
                    RoleCode = Constants.Roles.Coach,
                    PermissionCode = Constants.Permissions.UserLookup,
                    Granted = true,
                },
                new RolePermission
                {
                    RoleCode = Constants.Roles.ClubAdmin,
                    PermissionCode = Constants.Permissions.IdentityAdmin,
                    Granted = true,
                });
            await context.SaveChangesAsync(cancellationToken);

            var principal = await ClaimsTransformation.CreateAsync(
                context,
                "usr_coach_test",
                "ses_test",
                ["mock_persona"],
                cancellationToken);

            Assert.NotNull(principal);
            Assert.Equal("usr_coach_test", principal.FindFirst(Constants.Claims.Subject)?.Value);
            Assert.Equal("ses_test", principal.FindFirst(Constants.Claims.SessionId)?.Value);
            Assert.Equal("true", principal.FindFirst("email_verified")?.Value);
            Assert.Equal("false", principal.FindFirst("phone_verified")?.Value);
            Assert.Equal([Constants.Roles.Coach], principal.FindAll("role").Select(claim => claim.Value));
            var assignments = new UserPermissionAssignmentService(context, TimeProvider.System);
            principal.SetResources(IntegrationClients.IdentityApiAudience);
            await ClaimsTransformation.RefreshUserPermissionsAsync(principal, context, assignments, cancellationToken);
            Assert.Empty(principal.FindAll(Constants.Claims.Permissions));

            foreach (var code in new[] { Constants.Permissions.UserSummaryRead, Constants.Permissions.IdentityAdmin, Constants.Permissions.UserVerify })
            {
                context.Permissions.Add(new Permission
                {
                    Code = code,
                    OwnerModule = Constants.Catalog.OwnerModule,
                    Label = "Permiso de prueba",
                    Description = "Prueba",
                    CatalogVersion = "test",
                });
            }
            context.UserPermissionAssignments.AddRange(
                new UserPermissionAssignment { Id = "asg_direct", UserId = "usr_coach_test", PermissionCode = Constants.Permissions.UserSummaryRead, AssignedAtUtc = DateTimeOffset.UtcNow },
                new UserPermissionAssignment { Id = "asg_service", UserId = "usr_coach_test", PermissionCode = Constants.Permissions.UserVerify, AssignedAtUtc = DateTimeOffset.UtcNow },
                new UserPermissionAssignment { Id = "asg_old", UserId = "usr_coach_test", PermissionCode = Constants.Permissions.IdentityAdmin, AssignedAtUtc = DateTimeOffset.UtcNow, RevokedAtUtc = DateTimeOffset.UtcNow });
            await context.SaveChangesAsync(cancellationToken);
            await ClaimsTransformation.RefreshUserPermissionsAsync(principal, context, assignments, cancellationToken);
            var permission = Assert.Single(principal.FindAll(Constants.Claims.Permissions));
            Assert.Equal(Constants.Permissions.UserSummaryRead, permission.Value);
            Assert.Equal([OpenIddictConstants.Destinations.AccessToken], permission.GetDestinations());

            principal.SetResources(IntegrationClients.DeportivaApiAudience);
            await ClaimsTransformation.RefreshUserPermissionsAsync(principal, context, assignments, cancellationToken);
            Assert.Empty(principal.FindAll(Constants.Claims.Permissions));
            Assert.Equal([Constants.Roles.Coach], principal.FindAll("role").Select(claim => claim.Value));
        }

        /// <summary>
        /// No permite construir una identidad para una persona inactiva o bloqueada.
        /// </summary>
        [Fact]
        public async Task CreateAsyncRejectsPersonaThatCannotAuthorize()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var context = CreateContext();
            context.MockPersonas.Add(new MockPersona
            {
                Key = "inactive.test",
                UserId = "usr_inactive_test",
                DisplayName = "Persona inactiva",
                Email = "inactive.test@mock.g1.com",
                FixtureVersion = "test",
                Status = PersonaStatus.Inactive,
            });
            await context.SaveChangesAsync(cancellationToken);

            var principal = await ClaimsTransformation.CreateAsync(
                context,
                "usr_inactive_test",
                "ses_test",
                ["mock_persona"],
                cancellationToken);

            Assert.Null(principal);
        }

        /// <summary>
        /// Mantiene los datos de contacto y autorización fuera del ID token cuando el contrato no los permite.
        /// </summary>
        [Fact]
        public async Task CreateAsyncUsesContractualTokenDestinations()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var context = CreateContext();
            context.MockPersonas.Add(new MockPersona
            {
                Key = "member.test",
                UserId = "usr_member_test",
                DisplayName = "Socio de prueba",
                Email = "member.test@mock.g1.com",
                EmailVerified = true,
                PhoneVerified = true,
                FixtureVersion = "test",
            });
            await context.SaveChangesAsync(cancellationToken);

            var principal = await ClaimsTransformation.CreateAsync(
                context,
                "usr_member_test",
                "ses_test",
                ["mock_persona"],
                cancellationToken);

            Assert.NotNull(principal);
            Assert.Equal(
                ["access_token", "id_token"],
                principal.FindFirst("email_verified")!.GetDestinations());
            Assert.Equal(["access_token", "id_token"], principal.FindFirst(Constants.Claims.SessionId)!.GetDestinations());
            Assert.Equal(["access_token"], principal.FindFirst("phone_verified")!.GetDestinations());
        }

        /// <summary>
        /// Retira los claims de correo cuando el scope email no está concedido.
        /// </summary>
        [Fact]
        public async Task FilterClaimsByGrantedScopesRemovesEmailClaimsWithoutEmailScope()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var context = CreateContext();
            context.MockPersonas.Add(new MockPersona
            {
                Key = "member.filter",
                UserId = "usr_member_filter",
                DisplayName = "Socio de filtrado",
                Email = "member.filter@mock.g1.com",
                EmailVerified = true,
                FixtureVersion = "test",
            });
            await context.SaveChangesAsync(cancellationToken);

            var principal = await ClaimsTransformation.CreateAsync(
                context,
                "usr_member_filter",
                "ses_filter",
                ["mock_persona"],
                cancellationToken);

            Assert.NotNull(principal);
            principal.SetScopes([
                OpenIddictConstants.Scopes.OpenId,
                OpenIddictConstants.Scopes.Profile,
            ]);
            Assert.False(ClaimsTransformation.HasGrantedScope(principal, OpenIddictConstants.Scopes.Email));

            ClaimsTransformation.FilterClaimsByGrantedScopes(principal);

            Assert.DoesNotContain(principal.Claims, claim => claim.Type == "email");
            Assert.DoesNotContain(principal.Claims, claim => claim.Type == "email_verified");
            Assert.Equal("usr_member_filter", principal.FindFirst(OpenIddictConstants.Claims.Subject)?.Value);
            Assert.Equal("Socio de filtrado", principal.FindFirst(OpenIddictConstants.Claims.Name)?.Value);
        }

        /// <summary>
        /// Conserva los claims de correo y sus destinos cuando el scope email está concedido.
        /// </summary>
        [Fact]
        public async Task FilterClaimsByGrantedScopesKeepsEmailClaimsWithEmailScope()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var context = CreateContext();
            context.MockPersonas.Add(new MockPersona
            {
                Key = "member.filter",
                UserId = "usr_member_filter",
                DisplayName = "Socio de filtrado",
                Email = "member.filter@mock.g1.com",
                EmailVerified = true,
                FixtureVersion = "test",
            });
            await context.SaveChangesAsync(cancellationToken);

            var principal = await ClaimsTransformation.CreateAsync(
                context,
                "usr_member_filter",
                "ses_filter",
                ["mock_persona"],
                cancellationToken);

            Assert.NotNull(principal);
            principal.SetScopes([
                OpenIddictConstants.Scopes.OpenId,
                OpenIddictConstants.Scopes.Profile,
                OpenIddictConstants.Scopes.Email,
            ]);
            Assert.True(ClaimsTransformation.HasGrantedScope(principal, OpenIddictConstants.Scopes.Email));

            ClaimsTransformation.FilterClaimsByGrantedScopes(principal);

            var email = Assert.Single(principal.FindAll("email"));
            Assert.Equal("member.filter@mock.g1.com", email.Value);
            Assert.Equal(
                [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],
                email.GetDestinations());
            var emailVerified = Assert.Single(principal.FindAll("email_verified"));
            Assert.Equal("true", emailVerified.Value);
            Assert.Equal(
                [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],
                emailVerified.GetDestinations());
        }

        /// <summary>
        /// Reconoce el claim público scope de un access token validado como respaldo del scope concedido.
        /// </summary>
        [Fact]
        public void HasGrantedScopeReadsPublicScopeClaimFallback()
        {
            var withoutEmail = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("scope", "openid profile"),
                new Claim("email", "member.filter@mock.g1.com"),
                new Claim("email_verified", "true"),
            ]));
            Assert.False(ClaimsTransformation.HasGrantedScope(withoutEmail, OpenIddictConstants.Scopes.Email));

            ClaimsTransformation.FilterClaimsByGrantedScopes(withoutEmail);

            Assert.Null(withoutEmail.FindFirst("email"));
            Assert.Null(withoutEmail.FindFirst("email_verified"));

            var withEmail = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("scope", "openid profile email"),
            ]));
            Assert.True(ClaimsTransformation.HasGrantedScope(withEmail, OpenIddictConstants.Scopes.Email));
        }

        private static G1IdentityDbContext CreateContext()
        {
            return new G1IdentityDbContext(
                new DbContextOptionsBuilder<G1IdentityDbContext>()
                    .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                    .Options);
        }
    }
}
