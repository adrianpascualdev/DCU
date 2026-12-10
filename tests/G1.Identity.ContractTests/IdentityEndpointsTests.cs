using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using G1.Identity.Mock;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Extensions;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SessionMutationResult = G1.Identity.Mock.Models.SessionMutationResult;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Pruebas de contrato para los endpoints de identidad del usuario autenticado
    /// y consulta mínima de terceros (T036 y T037).
    /// </summary>
    public sealed class IdentityEndpointsTests
    {
        private const string MePath = @"/api/v1/identity/me";
        private const string UserSummaryTemplate = @"/api/v1/identity/users/{userId}/summary";
        private const string UserLookupPath = @"/api/v1/identity/users/lookup";
        private const string TestAuthScheme = @"TestIdentity";
        private const string TestUserIdHeader = @"X-Test-UserId";
        private const string TestSessionIdHeader = @"X-Test-SessionId";
        private const string TestRolesHeader = @"X-Test-Roles";
        private const string TestPermissionsHeader = @"X-Test-Permissions";

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> devuelve 200 conforme al esquema <c>MeResponse</c>,
        /// con cabeceras <c>Cache-Control: no-store</c> y <c>X-Correlation-ID</c>,
        /// roles activos y permisos efectivos de la persona autenticada.
        /// </summary>
        [Fact]
        public async Task GetMeReturnsContractMeResponseWithNoStoreAndCorrelationId()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var now = DateTimeOffset.UtcNow;
            var session = await SeedSessionAsync(
                host.Services,
                sessionId: @"ses_me_admin_active",
                userId: @"usr_admin_club",
                createdAt: now.AddMinutes(-5),
                expiresAt: now.AddMinutes(25),
                absoluteExpiresAt: now.AddHours(11),
                status: SessionStatus.Active,
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_admin_club",
                sessionId: session.SessionId,
                roles: new[] { Constants.Roles.ClubAdmin });
            request.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, @"corr-me-200");

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);
            Assert.Equal(@"corr-me-200", Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId)));

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;

            Assert.Equal(@"usr_admin_club", root.GetProperty(@"userId").GetString());
            Assert.Equal(@"Admin G1", root.GetProperty(@"displayName").GetString());
            Assert.Equal(@"admin@mock.g1.com", root.GetProperty(@"email").GetString());
            Assert.True(root.GetProperty(@"emailVerified").GetBoolean());
            Assert.True(root.GetProperty(@"phoneVerified").GetBoolean());
            Assert.Equal(session.SessionId, root.GetProperty(@"sessionId").GetString());
            Assert.Equal(session.CreatedAt, root.GetProperty(@"authenticatedAt").GetDateTimeOffset());
            Assert.Equal(session.ExpiresAt, root.GetProperty(@"expiresAt").GetDateTimeOffset());
            Assert.False(root.TryGetProperty(@"phone", out _));

            var roles = ReadStringArray(root, @"roles");
            Assert.Equal(new[] { Constants.Roles.ClubAdmin }, roles);

            var permissions = ReadStringArray(root, @"permissions");
            Assert.Equal(
                new[]
                {
                    Constants.Permissions.IdentityAdmin,
                    Constants.Permissions.UserLookup,
                    Constants.Permissions.UserSummaryRead,
                },
                permissions);

            var authMethods = ReadStringArray(root, @"authenticationMethods");
            Assert.Equal(new[] { @"pwd", @"mock_persona" }, authMethods);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> devuelve permisos vacíos para una persona
        /// con correo sin verificar y excluye asignaciones de rol revocadas.
        /// </summary>
        [Fact]
        public async Task GetMeReturnsLimitedPermissionsForUnverifiedEmailAndExcludesRevokedRoleAssignments()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var now = DateTimeOffset.UtcNow;
            using (var scope = host.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                dbContext.RoleAssignments.Add(new RoleAssignment
                {
                    AssignmentId = @"asg_usr_unverified_revoked_admin",
                    UserId = @"usr_unverified_email",
                    RoleCode = Constants.Roles.ClubAdmin,
                    GrantedBy = @"system",
                    GrantedAt = now.AddDays(-1),
                    RevokedAt = now.AddHours(-1),
                    Reason = @"Asignación revocada para verificación de contrato",
                });
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            await SeedSessionAsync(
                host.Services,
                sessionId: @"ses_me_unverified",
                userId: @"usr_unverified_email",
                createdAt: now.AddMinutes(-2),
                expiresAt: now.AddMinutes(28),
                absoluteExpiresAt: now.AddHours(11),
                status: SessionStatus.Active,
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_unverified_email",
                sessionId: @"ses_me_unverified",
                roles: new[] { Constants.Roles.Member });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);
            Assert.False(String.IsNullOrWhiteSpace(Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId))));

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = document.RootElement;

            Assert.False(root.GetProperty(@"emailVerified").GetBoolean());
            Assert.Equal(new[] { Constants.Roles.Member }, ReadStringArray(root, @"roles"));
            Assert.Empty(ReadStringArray(root, @"permissions"));
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> resuelve permisos exclusivamente desde
        /// <see cref="UserPermissionAssignment"/>, no deduce permisos de roles (ni siquiera de <c>club_admin</c>)
        /// y devuelve permisos directos incluso para usuarios sin roles asignados (T084 y T085).
        /// </summary>
        [Fact]
        public async Task GetMeResolvesDirectPermissionsOnlyAndNeverDerivesPermissionsFromRoles()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            // 1. Asignar el rol club_admin a coach.ana sin conceder UserPermissionAssignment: /me debe devolver permissions=[].
            using (var scope = host.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                dbContext.RoleAssignments.Add(new RoleAssignment
                {
                    AssignmentId = @"asg_usr_coach_ana_club_admin_no_perm",
                    UserId = @"usr_coach_ana",
                    RoleCode = Constants.Roles.ClubAdmin,
                    GrantedBy = @"system",
                    GrantedAt = DateTimeOffset.UtcNow,
                    Reason = @"Verificación D-018: rol privilegiado sin permisos directos",
                });
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_me_coach_privileged_role",
                userId: @"usr_coach_ana",
                cancellationToken: cancellationToken);

            using var coachRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_coach_ana",
                sessionId: @"ses_me_coach_privileged_role",
                roles: new[] { Constants.Roles.ClubAdmin, Constants.Roles.Coach });

            using var coachResponse = await host.Client.SendAsync(coachRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                coachResponse,
                MePath,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            using var coachDoc = JsonDocument.Parse(await coachResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(new[] { Constants.Roles.ClubAdmin, Constants.Roles.Coach }, ReadStringArray(coachDoc.RootElement, @"roles"));
            Assert.Empty(ReadStringArray(coachDoc.RootElement, @"permissions"));

            // 2. Conceder un permiso directo a usr_no_role (sin ningún rol): /me debe reflejarlo inmediatamente.
            using (var scope = host.Services.CreateScope())
            {
                var permissionService = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();
                var grantResult = await permissionService.GrantAsync(
                    @"usr_no_role",
                    Constants.Permissions.UserLookup,
                    @"usr_admin_club",
                    @"corr-me-direct-grant",
                    cancellationToken);

                Assert.True(grantResult.Succeeded);
            }

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_me_no_role_direct_perm",
                userId: @"usr_no_role",
                cancellationToken: cancellationToken);

            using var noRoleRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_no_role",
                sessionId: @"ses_me_no_role_direct_perm");

            using var noRoleResponse = await host.Client.SendAsync(noRoleRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                noRoleResponse,
                MePath,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            using var noRoleDoc = JsonDocument.Parse(await noRoleResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Empty(ReadStringArray(noRoleDoc.RootElement, @"roles"));
            Assert.Equal(new[] { Constants.Permissions.UserLookup }, ReadStringArray(noRoleDoc.RootElement, @"permissions"));
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> refleja inmediatamente las revocaciones y reconcesiones
        /// realizadas sobre <see cref="UserPermissionAssignment"/> (D-018, D-022 y T085).
        /// </summary>
        [Fact]
        public async Task GetMeReflectsDirectPermissionRevocationAndRegrantImmediately()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_me_admin_revoke_live",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            // Estado inicial: los 3 permisos directos sembrados para usr_admin_club.
            using (var beforeRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_admin_club",
                sessionId: @"ses_me_admin_revoke_live",
                roles: new[] { Constants.Roles.ClubAdmin }))
            using (var beforeResponse = await host.Client.SendAsync(beforeRequest, cancellationToken))
            {
                await ContractResponseAssertions.MatchesAsync(beforeResponse, MePath, @"get", HttpStatusCode.OK, cancellationToken);
                using var beforeDoc = JsonDocument.Parse(await beforeResponse.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(
                    new[]
                    {
                        Constants.Permissions.IdentityAdmin,
                        Constants.Permissions.UserLookup,
                        Constants.Permissions.UserSummaryRead,
                    },
                    ReadStringArray(beforeDoc.RootElement, @"permissions"));
            }

            // Revocar identity.admin: /me deja de devolverlo al instante.
            using (var scope = host.Services.CreateScope())
            {
                var permissionService = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();
                var revokeResult = await permissionService.RevokeAsync(
                    @"usr_admin_club",
                    Constants.Permissions.IdentityAdmin,
                    @"usr_admin_club",
                    @"corr-me-revoke-live",
                    cancellationToken);

                Assert.True(revokeResult.Succeeded);
            }

            using (var afterRevokeRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_admin_club",
                sessionId: @"ses_me_admin_revoke_live",
                roles: new[] { Constants.Roles.ClubAdmin }))
            using (var afterRevokeResponse = await host.Client.SendAsync(afterRevokeRequest, cancellationToken))
            {
                await ContractResponseAssertions.MatchesAsync(afterRevokeResponse, MePath, @"get", HttpStatusCode.OK, cancellationToken);
                using var afterRevokeDoc = JsonDocument.Parse(await afterRevokeResponse.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(
                    new[]
                    {
                        Constants.Permissions.UserLookup,
                        Constants.Permissions.UserSummaryRead,
                    },
                    ReadStringArray(afterRevokeDoc.RootElement, @"permissions"));
            }

            // Reconceder identity.admin: /me vuelve a incluirlo de inmediato.
            using (var scope = host.Services.CreateScope())
            {
                var permissionService = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();
                var regrantResult = await permissionService.GrantAsync(
                    @"usr_admin_club",
                    Constants.Permissions.IdentityAdmin,
                    @"usr_admin_club",
                    @"corr-me-regrant-live",
                    cancellationToken);

                Assert.True(regrantResult.Succeeded);
            }

            using (var afterRegrantRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_admin_club",
                sessionId: @"ses_me_admin_revoke_live",
                roles: new[] { Constants.Roles.ClubAdmin }))
            using (var afterRegrantResponse = await host.Client.SendAsync(afterRegrantRequest, cancellationToken))
            {
                await ContractResponseAssertions.MatchesAsync(afterRegrantResponse, MePath, @"get", HttpStatusCode.OK, cancellationToken);
                using var afterRegrantDoc = JsonDocument.Parse(await afterRegrantResponse.Content.ReadAsStringAsync(cancellationToken));
                Assert.Equal(
                    new[]
                    {
                        Constants.Permissions.IdentityAdmin,
                        Constants.Permissions.UserLookup,
                        Constants.Permissions.UserSummaryRead,
                    },
                    ReadStringArray(afterRegrantDoc.RootElement, @"permissions"));
            }
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> devuelve 401 con código <c>identity.session.required</c>
        /// cuando la petición no incluye autenticación.
        /// </summary>
        [Fact]
        public async Task GetMeReturns401SessionRequiredWithoutAuthentication()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            using var response = await host.Client.GetAsync(MePath, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.Unauthorized,
                cancellationToken);

            AssertNoStoreHeader(response);
            Assert.False(String.IsNullOrWhiteSpace(Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId))));

            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.SessionRequired, problem.RootElement.GetProperty(@"code").GetString());
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> devuelve 401 con código <c>identity.session.invalid</c>
        /// cuando la sesión indicada en <c>sid</c> está revocada, caducada por estado o expirada por tiempo.
        /// </summary>
        /// <param name="scenario">Escenario de sesión inválida a verificar.</param>
        [Theory]
        [InlineData(@"revoked")]
        [InlineData(@"expired_status")]
        [InlineData(@"expired_idle")]
        [InlineData(@"expired_absolute")]
        [InlineData(@"foreign_session")]
        [InlineData(@"missing_sid")]
        public async Task GetMeReturns401SessionInvalidWhenSessionIsRevokedExpiredOrForeign(string scenario)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var now = DateTimeOffset.UtcNow;
            string? sessionId = @"ses_invalid_case";

            switch (scenario)
            {
                case @"revoked":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        @"usr_coach_ana",
                        now.AddMinutes(-10),
                        now.AddMinutes(20),
                        now.AddHours(10),
                        SessionStatus.Revoked,
                        cancellationToken);
                    break;
                case @"expired_status":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        @"usr_coach_ana",
                        now.AddMinutes(-40),
                        now.AddMinutes(-10),
                        now.AddHours(10),
                        SessionStatus.Expired,
                        cancellationToken);
                    break;
                case @"expired_idle":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        @"usr_coach_ana",
                        now.AddMinutes(-40),
                        now.AddSeconds(-1),
                        now.AddHours(10),
                        SessionStatus.Active,
                        cancellationToken);
                    break;
                case @"expired_absolute":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        @"usr_coach_ana",
                        now.AddHours(-13),
                        now.AddMinutes(10),
                        now.AddSeconds(-1),
                        SessionStatus.Active,
                        cancellationToken);
                    break;
                case @"foreign_session":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        @"usr_member_active",
                        now.AddMinutes(-5),
                        now.AddMinutes(25),
                        now.AddHours(10),
                        SessionStatus.Active,
                        cancellationToken);
                    break;
                case @"missing_sid":
                    sessionId = null;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario), scenario, @"Escenario no soportado.");
            }

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: @"usr_coach_ana",
                sessionId: sessionId,
                roles: new[] { Constants.Roles.Coach });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.Unauthorized,
                cancellationToken);

            AssertNoStoreHeader(response);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, problem.RootElement.GetProperty(@"code").GetString());
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> devuelve 401 con código <c>identity.session.invalid</c>
        /// cuando la persona está en estado <c>Inactive</c> o <c>Locked</c>, sin revelar el estado de la cuenta.
        /// </summary>
        /// <param name="userId">Identificador de la persona inactiva o bloqueada.</param>
        [Theory]
        [InlineData(@"usr_inactive")]
        [InlineData(@"usr_locked")]
        public async Task GetMeReturns401SessionInvalidWhenPersonaIsInactiveOrLocked(string userId)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var now = DateTimeOffset.UtcNow;
            var sessionId = $@"ses_status_{userId}";
            await SeedSessionAsync(
                host.Services,
                sessionId,
                userId,
                now.AddMinutes(-5),
                now.AddMinutes(25),
                now.AddHours(10),
                SessionStatus.Active,
                cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: userId,
                sessionId: sessionId,
                roles: new[] { Constants.Roles.Member });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.Unauthorized,
                cancellationToken);

            AssertNoStoreHeader(response);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, problem.RootElement.GetProperty(@"code").GetString());
            Assert.DoesNotContain(@"inactive", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"locked", body, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/summary</c> devuelve 200 conforme al contrato,
        /// con <c>Cache-Control: no-store</c>, sin exponer correo, teléfono ni datos de tutor (D-017).
        /// </summary>
        /// <param name="targetUserId">Usuario consultado.</param>
        /// <param name="expectedDisplayName">Nombre visible esperado.</param>
        /// <param name="expectedRole">Rol esperado.</param>
        /// <param name="expectedActive">Estado activo esperado.</param>
        [Theory]
        [InlineData(@"usr_player_minor", @"Jugador Menor", Constants.Roles.Player, true)]
        [InlineData(@"usr_member_unverified_phone", @"Socio Teléfono Pendiente", Constants.Roles.Member, true)]
        [InlineData(@"usr_inactive", @"Usuario Inactivo", Constants.Roles.Member, false)]
        public async Task GetUserSummaryReturnsMinimizedUserSummaryWithoutEmailPhoneOrTutorData(
            string targetUserId,
            string expectedDisplayName,
            string expectedRole,
            bool expectedActive)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_summary_reader",
                userId: @"usr_sports_manager",
                cancellationToken: cancellationToken);

            var requestPath = $@"/api/v1/identity/users/{targetUserId}/summary";
            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                requestPath,
                userId: @"usr_sports_manager",
                sessionId: @"ses_summary_reader",
                roles: new[] { Constants.Roles.SportsManager },
                permissions: new[] { Constants.Permissions.UserSummaryRead });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                UserSummaryTemplate,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000001", rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            AssertMinimizedUserSummary(root, targetUserId, expectedDisplayName, new[] { expectedRole }, expectedActive);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/summary</c> devuelve 403 con código
        /// <c>identity.permission.denied</c> cuando la persona autenticada carece del permiso de lectura de resúmenes.
        /// </summary>
        /// <param name="callerUserId">Usuario autenticado sin permiso de resumen.</param>
        /// <param name="callerRole">Rol asignado al usuario.</param>
        [Theory]
        [InlineData(@"usr_coach_ana", Constants.Roles.Coach)]
        [InlineData(@"usr_comms_staff", Constants.Roles.CommunicationsStaff)]
        [InlineData(@"usr_sports_manager", Constants.Roles.SportsManager)]
        [InlineData(@"usr_admin_club", Constants.Roles.ClubAdmin)]
        public async Task GetUserSummaryReturns403PermissionDeniedWithoutSummaryReadPermission(
            string callerUserId,
            string callerRole)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_summary_forbidden",
                userId: callerUserId,
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_player_minor/summary",
                userId: callerUserId,
                sessionId: @"ses_summary_forbidden",
                roles: new[] { callerRole });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                UserSummaryTemplate,
                @"get",
                HttpStatusCode.Forbidden,
                cancellationToken);

            AssertNoStoreHeader(response);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.PermissionDenied, problem.RootElement.GetProperty(@"code").GetString());
        }

        [Fact]
        public async Task GetUserSummaryAllowsPermissionClaimWithoutRoleClaim()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_direct_summary_permission",
                userId: @"usr_coach_ana",
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_player_minor/summary",
                userId: @"usr_coach_ana",
                sessionId: @"ses_direct_summary_permission",
                permissions: new[] { Constants.Permissions.UserSummaryRead });
            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                UserSummaryTemplate,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);
            AssertNoStoreHeader(response);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/summary</c> devuelve 401 sin autenticación
        /// y 404 con código <c>identity.user.not_found</c> si el usuario solicitado no existe.
        /// </summary>
        [Fact]
        public async Task GetUserSummaryReturns401WithoutAuthAnd404WhenUserDoesNotExist()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            using var unauthenticated = await host.Client.GetAsync(
                @"/api/v1/identity/users/usr_player_minor/summary",
                cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                unauthenticated,
                UserSummaryTemplate,
                @"get",
                HttpStatusCode.Unauthorized,
                cancellationToken);

            AssertNoStoreHeader(unauthenticated);
            using var unauthProblem = JsonDocument.Parse(await unauthenticated.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.SessionRequired, unauthProblem.RootElement.GetProperty(@"code").GetString());

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_summary_admin",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            using var notFoundRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_inexistente_01/summary",
                userId: @"usr_admin_club",
                sessionId: @"ses_summary_admin",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[] { Constants.Permissions.UserSummaryRead });

            using var notFound = await host.Client.SendAsync(notFoundRequest, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                notFound,
                UserSummaryTemplate,
                @"get",
                HttpStatusCode.NotFound,
                cancellationToken);

            AssertNoStoreHeader(notFound);
            using var notFoundProblem = JsonDocument.Parse(await notFound.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.UserNotFound, notFoundProblem.RootElement.GetProperty(@"code").GetString());
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/users/lookup</c> acepta lotes de hasta 100 identificadores,
        /// deduplica resultados manteniendo orden determinista, incluye <c>Cache-Control: no-store</c>
        /// y no expone correo, teléfono ni datos de tutor (D-017).
        /// </summary>
        [Fact]
        public async Task PostUserLookupDeduplicatesPreservesDeterministicOrderAndMinimizesData()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_lookup_comms",
                userId: @"usr_comms_staff",
                cancellationToken: cancellationToken);

            var payload = new
            {
                userIds = new[]
                {
                    @"usr_player_minor",
                    @"usr_missing_02",
                    @"usr_member_unverified_phone",
                    @"usr_player_minor",
                    @"usr_inactive",
                    @"usr_missing_02",
                    @"usr_missing_01",
                },
            };

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: @"usr_comms_staff",
                sessionId: @"ses_lookup_comms",
                roles: new[] { Constants.Roles.CommunicationsStaff },
                permissions: new[] { Constants.Permissions.UserLookup });
            request.Content = JsonContent.Create(payload);

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                UserLookupPath,
                @"post",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000001", rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;

            var users = root.GetProperty(@"users").EnumerateArray().ToList();
            Assert.Equal(3, users.Count);
            AssertMinimizedUserSummary(users[0], @"usr_player_minor", @"Jugador Menor", new[] { Constants.Roles.Player }, true);
            AssertMinimizedUserSummary(users[1], @"usr_member_unverified_phone", @"Socio Teléfono Pendiente", new[] { Constants.Roles.Member }, true);
            AssertMinimizedUserSummary(users[2], @"usr_inactive", @"Usuario Inactivo", new[] { Constants.Roles.Member }, false);

            var missing = ReadStringArray(root, @"missing");
            Assert.Equal(new[] { @"usr_missing_02", @"usr_missing_01" }, missing);
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/users/lookup</c> acepta exactamente el límite máximo de 100 identificadores.
        /// </summary>
        [Fact]
        public async Task PostUserLookupAcceptsMaximumBatchOf100Identifiers()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_lookup_max",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            var batch = new List<string>(100) { @"usr_coach_ana" };
            for (var index = 1; index < 100; index++)
            {
                batch.Add($@"usr_missing_{index:D3}");
            }

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: @"usr_admin_club",
                sessionId: @"ses_lookup_max",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[] { Constants.Permissions.UserLookup });
            request.Content = JsonContent.Create(new { userIds = batch });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                UserLookupPath,
                @"post",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Single(document.RootElement.GetProperty(@"users").EnumerateArray());
            Assert.Equal(99, document.RootElement.GetProperty(@"missing").GetArrayLength());
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/users/lookup</c> devuelve 403 con código
        /// <c>identity.permission.denied</c> cuando la persona autenticada carece del permiso de lookup,
        /// y 401 con código <c>identity.session.required</c> sin autenticación.
        /// </summary>
        [Fact]
        public async Task PostUserLookupRequiresAuthenticationAndLookupPermission()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            using var anonymousRequest = new HttpRequestMessage(HttpMethod.Post, UserLookupPath)
            {
                Content = JsonContent.Create(new { userIds = new[] { @"usr_coach_ana" } }),
            };
            using var anonymousResponse = await host.Client.SendAsync(anonymousRequest, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                anonymousResponse,
                UserLookupPath,
                @"post",
                HttpStatusCode.Unauthorized,
                cancellationToken);

            AssertNoStoreHeader(anonymousResponse);
            using var unauthProblem = JsonDocument.Parse(await anonymousResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.SessionRequired, unauthProblem.RootElement.GetProperty(@"code").GetString());

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_lookup_forbidden",
                userId: @"usr_coach_ana",
                cancellationToken: cancellationToken);

            using var forbiddenRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: @"usr_coach_ana",
                sessionId: @"ses_lookup_forbidden",
                roles: new[] { Constants.Roles.Coach });
            forbiddenRequest.Content = JsonContent.Create(new { userIds = new[] { @"usr_player_minor" } });

            using var forbiddenResponse = await host.Client.SendAsync(forbiddenRequest, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                forbiddenResponse,
                UserLookupPath,
                @"post",
                HttpStatusCode.Forbidden,
                cancellationToken);

            AssertNoStoreHeader(forbiddenResponse);
            using var forbiddenProblem = JsonDocument.Parse(await forbiddenResponse.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.PermissionDenied, forbiddenProblem.RootElement.GetProperty(@"code").GetString());
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/users/lookup</c> devuelve 400 con código
        /// <c>identity.request.invalid</c> si la lista está vacía, supera 100 elementos o contiene identificadores inválidos.
        /// </summary>
        /// <param name="scenario">Escenario de petición inválida.</param>
        [Theory]
        [InlineData(@"empty")]
        [InlineData(@"over_100")]
        [InlineData(@"over_100_with_duplicates")]
        [InlineData(@"invalid_prefix")]
        [InlineData(@"malformed_json")]
        public async Task PostUserLookupReturns400RequestInvalidForEmptyOverLimitOrMalformedPayload(string scenario)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_lookup_bad_request",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: @"usr_admin_club",
                sessionId: @"ses_lookup_bad_request",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[] { Constants.Permissions.UserLookup });

            switch (scenario)
            {
                case @"empty":
                    request.Content = JsonContent.Create(new { userIds = Array.Empty<string>() });
                    break;
                case @"over_100":
                    request.Content = JsonContent.Create(new
                    {
                        userIds = Enumerable.Range(1, 101).Select(index => $@"usr_batch_{index:D3}").ToArray(),
                    });
                    break;
                case @"over_100_with_duplicates":
                    request.Content = JsonContent.Create(new
                    {
                        userIds = Enumerable.Repeat(@"usr_coach_ana", 101).ToArray(),
                    });
                    break;
                case @"invalid_prefix":
                    request.Content = JsonContent.Create(new { userIds = new[] { @"not_a_user_id" } });
                    break;
                case @"malformed_json":
                    request.Content = new StringContent(@"{""userIds"": [", Encoding.UTF8, Constants.ContentTypes.Json);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario), scenario, @"Escenario no soportado.");
            }

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                UserLookupPath,
                @"post",
                HttpStatusCode.BadRequest,
                cancellationToken);

            AssertNoStoreHeader(response);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.RequestInvalid, problem.RootElement.GetProperty(@"code").GetString());
        }

        /// <summary>
        /// Verifica que tras revocar una sesión activa mediante <see cref="ISessionService.Revoke"/>,
        /// tanto <c>/me</c> como <c>/users/{userId}/summary</c> y <c>/users/lookup</c> devuelven 401
        /// con código <c>identity.session.invalid</c> y <c>Cache-Control: no-store</c>.
        /// </summary>
        [Fact]
        public async Task IdentityEndpointsReturn401SessionInvalidAfterSessionServiceRevoke()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string callerUserId = @"usr_admin_club";
            const string sessionId = @"ses_service_revoke_case";
            var roles = new[] { Constants.Roles.ClubAdmin };

            var sessionService = host.Services.GetRequiredService<ISessionService>();
            sessionService.Create(
                sessionId,
                callerUserId,
                @"cli_mock_spa",
                new[] { @"pwd", @"mock_persona" },
                @"Navegador de pruebas");

            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, sessionId, roles, cancellationToken);

            var revokeResult = sessionService.Revoke(callerUserId, sessionId, Constants.Sessions.UserRevokedReason);
            Assert.Equal(SessionMutationResult.Revoked, revokeResult);

            await AssertAllIdentityEndpointsReturnSessionInvalidAsync(host.Client, callerUserId, sessionId, roles, cancellationToken);
        }

        /// <summary>
        /// Verifica que tras ejecutar <see cref="ISessionService.RevokeAll"/> con <c>keepCurrentSession=false</c>,
        /// las sesiones revocadas devuelven 401 <c>identity.session.invalid</c> y <c>Cache-Control: no-store</c>
        /// en <c>/me</c>, <c>/users/{userId}/summary</c> y <c>/users/lookup</c>.
        /// </summary>
        [Fact]
        public async Task IdentityEndpointsReturn401SessionInvalidAfterRevokeAllWithoutKeepingCurrentSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string callerUserId = @"usr_admin_club";
            const string currentSessionId = @"ses_revoke_all_current";
            const string otherSessionId = @"ses_revoke_all_other";
            var roles = new[] { Constants.Roles.ClubAdmin };

            var sessionService = host.Services.GetRequiredService<ISessionService>();
            sessionService.Create(
                currentSessionId,
                callerUserId,
                @"cli_mock_spa",
                new[] { @"pwd", @"mock_persona" },
                @"Navegador principal");
            sessionService.Create(
                otherSessionId,
                callerUserId,
                @"cli_mock_spa",
                new[] { @"pwd", @"mock_persona" },
                @"Navegador secundario");

            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, currentSessionId, roles, cancellationToken);
            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, otherSessionId, roles, cancellationToken);

            var revokedCount = sessionService.RevokeAll(
                callerUserId,
                currentSessionId,
                keepCurrentSession: false,
                Constants.Sessions.UserRevokedReason);
            Assert.Equal(2, revokedCount);

            await AssertAllIdentityEndpointsReturnSessionInvalidAsync(host.Client, callerUserId, currentSessionId, roles, cancellationToken);
            await AssertAllIdentityEndpointsReturnSessionInvalidAsync(host.Client, callerUserId, otherSessionId, roles, cancellationToken);
        }

        /// <summary>
        /// Verifica que tras ejecutar <see cref="ISessionService.RevokeAll"/> con <c>keepCurrentSession=true</c>,
        /// la sesión revocada devuelve 401 <c>identity.session.invalid</c> en los tres endpoints mientras
        /// la sesión actual conservada continúa devolviendo 200 OK.
        /// </summary>
        [Fact]
        public async Task IdentityEndpointsRejectRevokedSessionAndAllowCurrentAfterRevokeAllKeepingCurrentSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string callerUserId = @"usr_admin_club";
            const string currentSessionId = @"ses_keep_current";
            const string otherSessionId = @"ses_revoked_secondary";
            var roles = new[] { Constants.Roles.ClubAdmin };

            var sessionService = host.Services.GetRequiredService<ISessionService>();
            sessionService.Create(
                currentSessionId,
                callerUserId,
                @"cli_mock_spa",
                new[] { @"pwd", @"mock_persona" },
                @"Navegador principal");
            sessionService.Create(
                otherSessionId,
                callerUserId,
                @"cli_mock_spa",
                new[] { @"pwd", @"mock_persona" },
                @"Navegador secundario");

            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, currentSessionId, roles, cancellationToken);
            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, otherSessionId, roles, cancellationToken);

            var revokedCount = sessionService.RevokeAll(
                callerUserId,
                currentSessionId,
                keepCurrentSession: true,
                Constants.Sessions.UserRevokedReason);
            Assert.Equal(1, revokedCount);

            await AssertAllIdentityEndpointsReturnSessionInvalidAsync(host.Client, callerUserId, otherSessionId, roles, cancellationToken);
            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, currentSessionId, roles, cancellationToken);
        }

        /// <summary>
        /// Verifica que cuando una sesión creada en <see cref="ISessionService"/> expira por inactividad
        /// o por tiempo absoluto, <c>/me</c>, <c>/users/{userId}/summary</c> y <c>/users/lookup</c>
        /// devuelven 401 <c>identity.session.invalid</c> y <c>Cache-Control: no-store</c>.
        /// </summary>
        /// <param name="expirationMode">Modo de expiración a verificar (<c>idle</c> o <c>absolute</c>).</param>
        [Theory]
        [InlineData(@"idle")]
        [InlineData(@"absolute")]
        public async Task IdentityEndpointsReturn401SessionInvalidWhenSessionServiceSessionExpires(string expirationMode)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
            await using var host = await CreateHostAsync(cancellationToken, timeProvider);

            const string callerUserId = @"usr_admin_club";
            var sessionId = $@"ses_service_exp_{expirationMode}";
            var roles = new[] { Constants.Roles.ClubAdmin };

            var sessionService = host.Services.GetRequiredService<ISessionService>();
            sessionService.Create(
                sessionId,
                callerUserId,
                @"cli_mock_spa",
                new[] { @"pwd", @"mock_persona" },
                @"Navegador de pruebas");

            await AssertAllIdentityEndpointsSucceedAsync(host.Client, callerUserId, sessionId, roles, cancellationToken);

            switch (expirationMode)
            {
                case @"idle":
                    timeProvider.Advance(TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));
                    break;
                case @"absolute":
                    for (var step = 0; step < 24; step++)
                    {
                        timeProvider.Advance(TimeSpan.FromMinutes(25));
                        Assert.True(sessionService.Touch(sessionId));
                    }

                    timeProvider.Advance(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(expirationMode), expirationMode, @"Escenario no soportado.");
            }

            await AssertAllIdentityEndpointsReturnSessionInvalidAsync(host.Client, callerUserId, sessionId, roles, cancellationToken);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/summary</c> y
        /// <c>POST /api/v1/identity/users/lookup</c> devuelven 401 <c>identity.session.invalid</c>
        /// antes de ejecutar su lógica cuando la sesión está revocada, expirada, es ajena, inexistente o falta <c>sid</c>.
        /// </summary>
        /// <param name="scenario">Escenario de sesión inválida a verificar.</param>
        [Theory]
        [InlineData(@"revoked")]
        [InlineData(@"expired_status")]
        [InlineData(@"expired_idle")]
        [InlineData(@"expired_absolute")]
        [InlineData(@"foreign_session")]
        [InlineData(@"foreign_service_session")]
        [InlineData(@"nonexistent_session")]
        [InlineData(@"invalid_sid_prefix")]
        [InlineData(@"missing_sid")]
        public async Task UserSummaryAndLookupReturn401SessionInvalidWhenSessionIsRevokedExpiredForeignOrMissing(string scenario)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string callerUserId = @"usr_admin_club";
            var roles = new[] { Constants.Roles.ClubAdmin };
            var now = DateTimeOffset.UtcNow;
            string? sessionId = @"ses_summary_lookup_invalid";

            switch (scenario)
            {
                case @"revoked":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        callerUserId,
                        now.AddMinutes(-10),
                        now.AddMinutes(20),
                        now.AddHours(10),
                        SessionStatus.Revoked,
                        cancellationToken);
                    break;
                case @"expired_status":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        callerUserId,
                        now.AddMinutes(-40),
                        now.AddMinutes(-10),
                        now.AddHours(10),
                        SessionStatus.Expired,
                        cancellationToken);
                    break;
                case @"expired_idle":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        callerUserId,
                        now.AddMinutes(-40),
                        now.AddSeconds(-1),
                        now.AddHours(10),
                        SessionStatus.Active,
                        cancellationToken);
                    break;
                case @"expired_absolute":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        callerUserId,
                        now.AddHours(-13),
                        now.AddMinutes(10),
                        now.AddSeconds(-1),
                        SessionStatus.Active,
                        cancellationToken);
                    break;
                case @"foreign_session":
                    await SeedSessionAsync(
                        host.Services,
                        sessionId,
                        @"usr_member_active",
                        now.AddMinutes(-5),
                        now.AddMinutes(25),
                        now.AddHours(10),
                        SessionStatus.Active,
                        cancellationToken);
                    break;
                case @"foreign_service_session":
                    host.Services.GetRequiredService<ISessionService>().Create(
                        sessionId,
                        @"usr_member_active",
                        @"cli_mock_spa",
                        new[] { @"pwd", @"mock_persona" },
                        @"Navegador ajeno");
                    break;
                case @"nonexistent_session":
                    sessionId = @"ses_nonexistent_for_summary_lookup";
                    break;
                case @"invalid_sid_prefix":
                    sessionId = @"invalid_session_without_prefix";
                    break;
                case @"missing_sid":
                    sessionId = null;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scenario), scenario, @"Escenario no soportado.");
            }

            await AssertAllIdentityEndpointsReturnSessionInvalidAsync(host.Client, callerUserId, sessionId, roles, cancellationToken);

            // Verifica además precedencia: 401 identity.session.invalid antes de evaluar userId (404) o payload (400).
            using var summaryInvalidTargetRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/invalid_user_id/summary",
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserSummaryRead });
            using var summaryInvalidTargetResponse = await host.Client.SendAsync(summaryInvalidTargetRequest, cancellationToken);
            await AssertSessionInvalidResponseAsync(summaryInvalidTargetResponse, UserSummaryTemplate, @"get", cancellationToken);

            using var lookupInvalidBodyRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserLookup });
            lookupInvalidBodyRequest.Content = JsonContent.Create(new { userIds = Array.Empty<string>() });
            using var lookupInvalidBodyResponse = await host.Client.SendAsync(lookupInvalidBodyRequest, cancellationToken);
            await AssertSessionInvalidResponseAsync(lookupInvalidBodyResponse, UserLookupPath, @"post", cancellationToken);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/summary</c> y
        /// <c>POST /api/v1/identity/users/lookup</c> devuelven 401 <c>identity.session.invalid</c>
        /// cuando la persona autenticada está en estado <c>Inactive</c>, <c>Locked</c> o no existe,
        /// igual que <c>/me</c> y sin revelar el estado de la cuenta.
        /// </summary>
        /// <param name="callerUserId">Identificador de la persona inactiva, bloqueada o desconocida.</param>
        [Theory]
        [InlineData(@"usr_inactive")]
        [InlineData(@"usr_locked")]
        [InlineData(@"usr_unknown_caller")]
        public async Task UserSummaryAndLookupReturn401SessionInvalidWhenPersonaIsInactiveLockedOrUnknown(string callerUserId)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var sessionId = $@"ses_caller_status_{callerUserId}";
            var roles = new[] { Constants.Roles.ClubAdmin };

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: sessionId,
                userId: callerUserId,
                cancellationToken: cancellationToken);

            using var meRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles);
            using var meResponse = await host.Client.SendAsync(meRequest, cancellationToken);
            var meBody = await AssertSessionInvalidResponseAsync(meResponse, MePath, @"get", cancellationToken);
            Assert.DoesNotContain(@"inactive", meBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"locked", meBody, StringComparison.OrdinalIgnoreCase);

            using var summaryRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_player_minor/summary",
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserSummaryRead });
            using var summaryResponse = await host.Client.SendAsync(summaryRequest, cancellationToken);
            var summaryBody = await AssertSessionInvalidResponseAsync(summaryResponse, UserSummaryTemplate, @"get", cancellationToken);
            Assert.DoesNotContain(@"inactive", summaryBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"locked", summaryBody, StringComparison.OrdinalIgnoreCase);

            using var lookupRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserLookup });
            lookupRequest.Content = JsonContent.Create(new { userIds = new[] { @"usr_player_minor" } });
            using var lookupResponse = await host.Client.SendAsync(lookupRequest, cancellationToken);
            var lookupBody = await AssertSessionInvalidResponseAsync(lookupResponse, UserLookupPath, @"post", cancellationToken);
            Assert.DoesNotContain(@"inactive", lookupBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"locked", lookupBody, StringComparison.OrdinalIgnoreCase);
        }

        private static void AssertNoStoreHeader(HttpResponseMessage response)
        {
            Assert.True(response.Headers.TryGetValues(Constants.Headers.CacheControl, out var values));
            Assert.Equal(Constants.Headers.NoStore, Assert.Single(values));
        }

        private static async Task AssertAllIdentityEndpointsSucceedAsync(
            HttpClient client,
            string callerUserId,
            string sessionId,
            IEnumerable<string> roles,
            CancellationToken cancellationToken)
        {
            using var meRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles);
            using var meResponse = await client.SendAsync(meRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(meResponse, MePath, @"get", HttpStatusCode.OK, cancellationToken);
            AssertNoStoreHeader(meResponse);

            using var summaryRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_player_minor/summary",
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserSummaryRead });
            using var summaryResponse = await client.SendAsync(summaryRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(summaryResponse, UserSummaryTemplate, @"get", HttpStatusCode.OK, cancellationToken);
            AssertNoStoreHeader(summaryResponse);

            using var lookupRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserLookup });
            lookupRequest.Content = JsonContent.Create(new { userIds = new[] { @"usr_player_minor" } });
            using var lookupResponse = await client.SendAsync(lookupRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(lookupResponse, UserLookupPath, @"post", HttpStatusCode.OK, cancellationToken);
            AssertNoStoreHeader(lookupResponse);
        }

        private static async Task AssertAllIdentityEndpointsReturnSessionInvalidAsync(
            HttpClient client,
            string callerUserId,
            string? sessionId,
            IEnumerable<string> roles,
            CancellationToken cancellationToken)
        {
            using var meRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                MePath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles);
            using var meResponse = await client.SendAsync(meRequest, cancellationToken);
            await AssertSessionInvalidResponseAsync(meResponse, MePath, @"get", cancellationToken);

            using var summaryRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/users/usr_player_minor/summary",
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserSummaryRead });
            using var summaryResponse = await client.SendAsync(summaryRequest, cancellationToken);
            await AssertSessionInvalidResponseAsync(summaryResponse, UserSummaryTemplate, @"get", cancellationToken);

            using var lookupRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: callerUserId,
                sessionId: sessionId,
                roles: roles,
                permissions: new[] { Constants.Permissions.UserLookup });
            lookupRequest.Content = JsonContent.Create(new { userIds = new[] { @"usr_player_minor" } });
            using var lookupResponse = await client.SendAsync(lookupRequest, cancellationToken);
            await AssertSessionInvalidResponseAsync(lookupResponse, UserLookupPath, @"post", cancellationToken);
        }

        private static async Task<string> AssertSessionInvalidResponseAsync(
            HttpResponseMessage response,
            string contractPath,
            string method,
            CancellationToken cancellationToken)
        {
            await ContractResponseAssertions.MatchesAsync(
                response,
                contractPath,
                method,
                HttpStatusCode.Unauthorized,
                cancellationToken);

            AssertNoStoreHeader(response);
            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            using var problem = JsonDocument.Parse(rawBody);
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, problem.RootElement.GetProperty(@"code").GetString());
            return rawBody;
        }

        private static Task<Session> SeedActiveSessionAsync(
            IServiceProvider services,
            string sessionId,
            string userId,
            CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            return SeedSessionAsync(
                services,
                sessionId: sessionId,
                userId: userId,
                createdAt: now.AddMinutes(-5),
                expiresAt: now.AddMinutes(25),
                absoluteExpiresAt: now.AddHours(11),
                status: SessionStatus.Active,
                cancellationToken: cancellationToken);
        }

        private static void AssertMinimizedUserSummary(
            JsonElement element,
            string expectedUserId,
            string expectedDisplayName,
            string[] expectedRoles,
            bool expectedActive)
        {
            var propertyNames = element.EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(new[] { @"active", @"displayName", @"roles", @"userId" }, propertyNames);
            Assert.Equal(expectedUserId, element.GetProperty(@"userId").GetString());
            Assert.Equal(expectedDisplayName, element.GetProperty(@"displayName").GetString());
            Assert.Equal(expectedRoles, ReadStringArray(element, @"roles"));
            Assert.Equal(expectedActive, element.GetProperty(@"active").GetBoolean());

            Assert.False(element.TryGetProperty(@"email", out _));
            Assert.False(element.TryGetProperty(@"phone", out _));
            Assert.False(element.TryGetProperty(@"tutor", out _));
            Assert.False(element.TryGetProperty(@"tutorId", out _));
            Assert.False(element.TryGetProperty(@"isMinor", out _));
        }

        private static string[] ReadStringArray(JsonElement element, string propertyName)
        {
            return element.GetProperty(propertyName)
                .EnumerateArray()
                .Select(item => item.GetString() ?? String.Empty)
                .ToArray();
        }

        private static HttpRequestMessage CreateAuthenticatedRequest(
            HttpMethod method,
            string path,
            string userId,
            string? sessionId = null,
            IEnumerable<string>? roles = null,
            IEnumerable<string>? permissions = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.TryAddWithoutValidation(TestUserIdHeader, userId);

            if (!String.IsNullOrWhiteSpace(sessionId))
            {
                request.Headers.TryAddWithoutValidation(TestSessionIdHeader, sessionId);
            }

            if (roles is not null)
            {
                var joinedRoles = String.Join(',', roles);
                if (!String.IsNullOrWhiteSpace(joinedRoles))
                {
                    request.Headers.TryAddWithoutValidation(TestRolesHeader, joinedRoles);
                }
            }

            if (permissions is not null)
            {
                var joinedPermissions = String.Join(',', permissions);
                if (!String.IsNullOrWhiteSpace(joinedPermissions))
                {
                    request.Headers.TryAddWithoutValidation(TestPermissionsHeader, joinedPermissions);
                }
            }

            return request;
        }

        private static async Task<Session> SeedSessionAsync(
            IServiceProvider services,
            string sessionId,
            string userId,
            DateTimeOffset createdAt,
            DateTimeOffset expiresAt,
            DateTimeOffset absoluteExpiresAt,
            SessionStatus status,
            CancellationToken cancellationToken)
        {
            using var scope = services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();

            var session = new Session
            {
                SessionId = sessionId,
                UserId = userId,
                ClientId = @"cli_mock_spa",
                CreatedAt = createdAt,
                LastSeenAt = createdAt,
                ExpiresAt = expiresAt,
                AbsoluteExpiresAt = absoluteExpiresAt,
                Status = status,
                AuthenticationMethods = new List<string> { @"pwd", @"mock_persona" },
                DeviceLabel = @"Navegador de pruebas",
            };

            dbContext.Sessions.Add(session);
            await dbContext.SaveChangesAsync(cancellationToken);
            return session;
        }

        private static async Task<TestHost> CreateHostAsync(
            CancellationToken cancellationToken,
            TimeProvider? timeProvider = null)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = Array.Empty<string>(),
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = Constants.Environments.Testing,
            });

            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [@"Identity:Issuer"] = @"https://localhost:7180",
                [@"Identity:Lifetimes:AuthorizationCode"] = @"00:05:00",
                [@"Identity:Lifetimes:AccessToken"] = @"00:05:00",
                [@"Identity:Lifetimes:IdentityToken"] = @"00:05:00",
                [@"Identity:Lifetimes:RefreshToken"] = @"08:00:00",
                [@"Identity:Session:IdleTimeout"] = @"00:30:00",
                [@"Identity:Session:AbsoluteTimeout"] = @"12:00:00",
                [@"Identity:Cors:AllowedOrigins:0"] = @"https://localhost:3000",
            });

            builder.Configure();
            if (timeProvider is not null)
            {
                builder.Services.AddSingleton(timeProvider);
            }

            builder.Services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthScheme;
                    options.DefaultChallengeScheme = TestAuthScheme;
                    options.DefaultForbidScheme = TestAuthScheme;
                })
                .AddScheme<AuthenticationSchemeOptions, TestIdentityAuthenticationHandler>(
                    TestAuthScheme,
                    _ => { });
            builder.Services.AddIdentityPersistence($@"IdentityEndpointsTests_{Guid.NewGuid():N}");
            builder.WebHost.UseUrls(@"http://127.0.0.1:0");

            var app = builder.Build();

            using (var scope = app.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                await dbContext.Database.EnsureCreatedAsync(cancellationToken);
                await SeedData.EnsureSeedDataAsync(dbContext, cancellationToken);
            }

            app.UseMiddlewares();
            app.MapIdentityEndpoints();
            await app.StartAsync(cancellationToken);

            var client = new HttpClient
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            return new TestHost(app, client, cancellationToken);
        }

        private sealed class TestIdentityAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
        {
            public TestIdentityAuthenticationHandler(
                IOptionsMonitor<AuthenticationSchemeOptions> options,
                ILoggerFactory logger,
                UrlEncoder encoder)
                : base(options, logger, encoder)
            {
            }

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (!Request.Headers.TryGetValue(TestUserIdHeader, out var userIdValues))
                {
                    return Task.FromResult(AuthenticateResult.NoResult());
                }

                var userId = userIdValues.ToString().Trim();
                if (String.IsNullOrWhiteSpace(userId))
                {
                    return Task.FromResult(AuthenticateResult.NoResult());
                }

                var claims = new List<Claim>
                {
                    new Claim(Constants.Claims.Subject, userId),
                    new Claim(ClaimTypes.NameIdentifier, userId),
                };

                if (Request.Headers.TryGetValue(TestSessionIdHeader, out var sessionValues))
                {
                    var sessionId = sessionValues.ToString().Trim();
                    if (!String.IsNullOrWhiteSpace(sessionId))
                    {
                        claims.Add(new Claim(Constants.Claims.SessionId, sessionId));
                    }
                }

                AddDelimitedClaims(claims, Constants.Claims.Roles, TestRolesHeader);
                AddDelimitedClaims(claims, Constants.Claims.Permissions, TestPermissionsHeader);

                var identity = new ClaimsIdentity(claims, Scheme.Name);
                var principal = new ClaimsPrincipal(identity);
                var ticket = new AuthenticationTicket(principal, Scheme.Name);
                return Task.FromResult(AuthenticateResult.Success(ticket));
            }

            private void AddDelimitedClaims(List<Claim> claims, string claimType, string headerName)
            {
                if (!Request.Headers.TryGetValue(headerName, out var headerValues))
                {
                    return;
                }

                foreach (var value in headerValues.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    claims.Add(new Claim(claimType, value));
                }
            }
        }

        private sealed class MutableTimeProvider : TimeProvider
        {
            private DateTimeOffset _utcNow;

            internal MutableTimeProvider(DateTimeOffset initialUtcNow)
            {
                _utcNow = initialUtcNow;
            }

            public override DateTimeOffset GetUtcNow()
            {
                return _utcNow;
            }

            internal void Advance(TimeSpan delta)
            {
                _utcNow = _utcNow.Add(delta);
            }
        }

        private sealed class TestHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly CancellationToken _cancellationToken;

            internal TestHost(WebApplication app, HttpClient client, CancellationToken cancellationToken)
            {
                _app = app;
                _cancellationToken = cancellationToken;
                Client = client;
            }

            internal HttpClient Client { get; }

            internal IServiceProvider Services => _app.Services;

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _app.StopAsync(_cancellationToken);
                await _app.DisposeAsync();
            }
        }
    }
}
