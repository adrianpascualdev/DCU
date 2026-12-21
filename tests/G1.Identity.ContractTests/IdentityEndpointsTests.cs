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
    /// Pruebas de contrato para los endpoints de identidad del usuario autenticado,
    /// consulta mínima de terceros y contratos intergrupales v2.0.0 (T036, T037 y T087).
    /// </summary>
    public sealed class IdentityEndpointsTests
    {
        private const string MePath = @"/api/v1/identity/me";
        private const string UserSummaryTemplate = @"/api/v1/identity/users/{userId}/summary";
        private const string UserLookupPath = @"/api/v1/identity/users/lookup";
        private const string UserVerificationTemplate = @"/api/v1/identity/users/{userId}/verification";
        private const string MeDelegationTemplate = @"/api/v1/identity/me/delegations/{subjectUserId}";
        private const string ContactsLookupPath = @"/api/v1/identity/contacts/lookup";
        private const string TestAuthScheme = @"TestIdentity";
        private const string TestUserIdHeader = @"X-Test-UserId";
        private const string TestSessionIdHeader = @"X-Test-SessionId";
        private const string TestRolesHeader = @"X-Test-Roles";
        private const string TestPermissionsHeader = @"X-Test-Permissions";
        private const string TestClientIdHeader = @"X-Test-ClientId";
        private const string TestAudienceHeader = @"X-Test-Audience";
        private const string TestScopeHeader = @"X-Test-Scope";
        private const string IdentityAudience = @"identity-api";
        private const string IdentityScope = @"identity.api";
        private const string G3ServiceClient = @"g3-service";
        private const string G4ServiceClient = @"g4-service";
        private const string ClubNotificationPurpose = @"club-notification";
        private const string InvalidRequestCode = @"INVALID_REQUEST";
        private const string UserNotFoundCode = @"USER_NOT_FOUND";
        private const string DelegationNotFoundCode = @"DELEGATION_NOT_FOUND";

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
        /// Verifica que los Bearer sin la audiencia identity-api no acceden a /me.
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData("socios-api")]
        [InlineData("g4-api")]
        [InlineData("identity-api,socios-api")]
        public async Task GetMeRejectsBearerWithoutTheIdentityAudience(string? audience)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);
            await SeedActiveSessionAsync(host.Services, "ses_me_wrong_audience", "usr_admin_club", cancellationToken);

            using var request = CreateAuthenticatedRequest(HttpMethod.Get, MePath,
                userId: "usr_admin_club", sessionId: "ses_me_wrong_audience", audience: audience);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "test-token");
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            AssertNoStoreHeader(response);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, problem.RootElement.GetProperty("code").GetString());
        }

        [Fact]
        public async Task GetMeRejectsServiceTokenWithTheIdentityAudienceAsForbidden()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);
            using var request = CreateServiceRequest(HttpMethod.Get, MePath,
                clientId: G3ServiceClient, permissions: new[] { Constants.Permissions.UserVerify });
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "test-token");
            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            AssertNoStoreHeader(response);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Constants.ErrorCodes.PermissionDenied, problem.RootElement.GetProperty("code").GetString());
        }

        /// <summary>
        /// Comprueba los permisos de /me con correo sin verificar y roles revocados.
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

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/verification</c> devuelve 200 con
        /// <c>status="active"</c> o <c>status="inactive"</c> sin perfil ni contacto usando un token de servicio
        /// <c>client_credentials</c> (sin <c>sid</c> ni persona en base de datos), con cabeceras
        /// <c>Cache-Control: no-store</c>, <c>X-Correlation-ID</c> y auditoría minimizada (T086, T087, SC-016).
        /// </summary>
        /// <param name="targetUserId">Identificador de la identidad consultada.</param>
        /// <param name="expectedStatus">Estado de verificación esperado (<c>active</c> o <c>inactive</c>).</param>
        [Theory]
        [InlineData(@"usr_member_active", @"active")]
        [InlineData(@"usr_inactive", @"inactive")]
        [InlineData(@"usr_locked", @"inactive")]
        public async Task GetUserVerificationReturnsActiveOrInactiveStatusForServiceTokenWithoutProfileOrContact(
            string targetUserId,
            string expectedStatus)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var requestPath = UserVerificationTemplate.Replace(@"{userId}", targetUserId, StringComparison.Ordinal);
            var correlationId = $@"corr-verify-{targetUserId}";
            using var request = CreateServiceRequest(
                HttpMethod.Get,
                requestPath,
                clientId: G3ServiceClient,
                permissions: new[] { Constants.Permissions.UserVerify });
            request.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, correlationId);

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response, UserVerificationTemplate, @"get", HttpStatusCode.OK, cancellationToken);
            AssertNoStoreHeader(response);
            Assert.Equal(correlationId, Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId)));

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000201", rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            var propertyNames = root.EnumerateObject()
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(new[] { @"status", @"userId" }, propertyNames);
            Assert.Equal(targetUserId, root.GetProperty(@"userId").GetString());
            Assert.Equal(expectedStatus, root.GetProperty(@"status").GetString());

            var auditService = host.Services.GetRequiredService<IAuditService>();
            var serviceEvent = Assert.Single(auditService.List());
            Assert.Equal(Constants.AuditEvents.IdentityVerification, serviceEvent.EventType);
            Assert.Equal(G3ServiceClient, serviceEvent.ActorUserId);
            Assert.Equal(targetUserId, serviceEvent.TargetId);
            Assert.Equal(expectedStatus, serviceEvent.Result);
            Assert.Equal(correlationId, serviceEvent.CorrelationId);

            using var scope = host.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var persistedAudit = Assert.Single(await dbContext.AuditEvents.AsNoTracking().ToListAsync(cancellationToken));
            Assert.StartsWith(@"evt_", persistedAudit.EventId, StringComparison.Ordinal);
            Assert.Equal(AuditEventType.IdentityVerification, persistedAudit.Type);
            Assert.Equal(G3ServiceClient, persistedAudit.ActorId);
            Assert.Equal(targetUserId, persistedAudit.TargetId);
            Assert.Equal(AuditEventResult.Success, persistedAudit.Result);
            Assert.Equal(correlationId, persistedAudit.CorrelationId);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/verification</c> devuelve 404
        /// <c>application/problem+json</c> con <c>code="USER_NOT_FOUND"</c> para una identidad inexistente
        /// y 400 <c>code="INVALID_REQUEST"</c> para un identificador mal formado, registrando auditoría (T086, T087).
        /// </summary>
        [Fact]
        public async Task GetUserVerificationReturns404UserNotFoundForMissingIdentityAnd400ForInvalidId()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string missingPath = @"/api/v1/identity/users/usr_inexistente_01/verification";
            using var notFoundRequest = CreateServiceRequest(
                HttpMethod.Get,
                missingPath,
                clientId: G3ServiceClient,
                permissions: new[] { Constants.Permissions.UserVerify });
            notFoundRequest.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, @"corr-verify-404");

            using var notFoundResponse = await host.Client.SendAsync(notFoundRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                notFoundResponse, UserVerificationTemplate, @"get", HttpStatusCode.NotFound, cancellationToken);
            await AssertIntegrationProblemAsync(
                notFoundResponse,
                HttpStatusCode.NotFound,
                UserNotFoundCode,
                missingPath,
                expectedCorrelationId: @"corr-verify-404",
                cancellationToken);

            const string invalidPath = @"/api/v1/identity/users/invalid_user_id/verification";
            using var badRequest = CreateServiceRequest(
                HttpMethod.Get,
                invalidPath,
                clientId: G3ServiceClient,
                permissions: new[] { Constants.Permissions.UserVerify });
            badRequest.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, @"corr-verify-400");

            using var badResponse = await host.Client.SendAsync(badRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                badResponse, UserVerificationTemplate, @"get", HttpStatusCode.BadRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                badResponse,
                HttpStatusCode.BadRequest,
                InvalidRequestCode,
                invalidPath,
                expectedCorrelationId: @"corr-verify-400",
                cancellationToken);

            var auditService = host.Services.GetRequiredService<IAuditService>();
            var events = auditService.List();
            Assert.Equal(2, events.Count);
            Assert.Equal(@"not_found", events[0].Result);
            Assert.Equal(@"usr_inexistente_01", events[0].TargetId);
            Assert.Equal(@"invalid", events[1].Result);
            Assert.Equal(@"invalid", events[1].TargetId);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/verification</c> devuelve 401
        /// <c>UNAUTHENTICATED</c> sin credenciales y 403 <c>FORBIDDEN</c> ante cliente, audiencia,
        /// scope, permiso o tipo de token incorrectos (T086, T087, SC-017).
        /// </summary>
        [Fact]
        public async Task GetUserVerificationReturns401WithoutCredentialsAnd403ForUnauthorizedTokens()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string path = @"/api/v1/identity/users/usr_member_active/verification";

            using var anonymousResponse = await host.Client.GetAsync(path, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                anonymousResponse, UserVerificationTemplate, @"get", HttpStatusCode.Unauthorized, cancellationToken);
            await AssertIntegrationProblemAsync(
                anonymousResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                path,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            using var wrongClientRequest = CreateServiceRequest(
                HttpMethod.Get,
                path,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.UserVerify });
            using var wrongClientResponse = await host.Client.SendAsync(wrongClientRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                wrongClientResponse, UserVerificationTemplate, @"get", HttpStatusCode.Forbidden, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongClientResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                path,
                expectedCorrelationId: null,
                cancellationToken);

            using var wrongPermissionRequest = CreateServiceRequest(
                HttpMethod.Get,
                path,
                clientId: G3ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            using var wrongPermissionResponse = await host.Client.SendAsync(wrongPermissionRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongPermissionResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                path,
                expectedCorrelationId: null,
                cancellationToken);

            using var wrongAudienceRequest = CreateServiceRequest(
                HttpMethod.Get,
                path,
                clientId: G3ServiceClient,
                audience: @"socios-api",
                permissions: new[] { Constants.Permissions.UserVerify });
            using var wrongAudienceResponse = await host.Client.SendAsync(wrongAudienceRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongAudienceResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                path,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            using var wrongScopeRequest = CreateServiceRequest(
                HttpMethod.Get,
                path,
                clientId: G3ServiceClient,
                scope: @"socios.api",
                permissions: new[] { Constants.Permissions.UserVerify });
            using var wrongScopeResponse = await host.Client.SendAsync(wrongScopeRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongScopeResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                path,
                expectedCorrelationId: null,
                cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_verify_human_caller",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            using var humanCallerRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                path,
                userId: @"usr_admin_club",
                sessionId: @"ses_verify_human_caller",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[] { Constants.Permissions.UserVerify },
                audience: IdentityAudience,
                scope: IdentityScope);
            using var humanCallerResponse = await host.Client.SendAsync(humanCallerRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                humanCallerResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                path,
                expectedCorrelationId: null,
                cancellationToken);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me/delegations/{subjectUserId}</c> devuelve 200 con
        /// <c>status="active"</c> y <c>modules</c> para el tutor autenticado obtenido desde <c>sub</c>,
        /// ignorando cualquier <c>guardianUserId</c> externo y registrando auditoría (T086, T087, SC-016).
        /// </summary>
        [Fact]
        public async Task GetDelegationReturnsActiveDelegationFromSubIgnoringExternalGuardianUserId()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_delegation_tutor_active",
                userId: @"usr_tutor_familiar",
                cancellationToken: cancellationToken);

            var requestPath = $@"{MeDelegationTemplate.Replace(@"{subjectUserId}", @"usr_player_minor", StringComparison.Ordinal)}?guardianUserId=usr_coach_ana";
            const string correlationId = @"corr-delegation-200";
            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                requestPath,
                userId: @"usr_tutor_familiar",
                sessionId: @"ses_delegation_tutor_active",
                roles: new[] { Constants.Roles.Tutor },
                audience: IdentityAudience,
                scope: IdentityScope);
            request.Headers.TryAddWithoutValidation(@"X-Guardian-UserId", @"usr_coach_ana");
            request.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, correlationId);

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response, MeDelegationTemplate, @"get", HttpStatusCode.OK, cancellationToken);
            AssertNoStoreHeader(response);
            Assert.Equal(correlationId, Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId)));

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000202", rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            Assert.Equal(@"usr_player_minor", root.GetProperty(@"subjectUserId").GetString());
            Assert.Equal(@"active", root.GetProperty(@"status").GetString());
            Assert.Equal(new[] { @"deportiva", @"socios" }, ReadStringArray(root, @"modules"));

            var auditService = host.Services.GetRequiredService<IAuditService>();
            var serviceEvent = Assert.Single(auditService.List());
            Assert.Equal(Constants.AuditEvents.GuardianDelegation, serviceEvent.EventType);
            Assert.Equal(@"usr_tutor_familiar", serviceEvent.ActorUserId);
            Assert.Equal(@"usr_player_minor", serviceEvent.TargetId);
            Assert.Equal(@"active", serviceEvent.Result);
            Assert.Equal(correlationId, serviceEvent.CorrelationId);

            using var scope = host.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var persistedAudit = Assert.Single(await dbContext.AuditEvents.AsNoTracking().ToListAsync(cancellationToken));
            Assert.Equal(AuditEventType.GuardianDelegation, persistedAudit.Type);
            Assert.Equal(@"usr_tutor_familiar", persistedAudit.ActorId);
            Assert.Equal(@"usr_player_minor", persistedAudit.TargetId);
            Assert.Equal(AuditEventResult.Success, persistedAudit.Result);
            Assert.Equal(correlationId, persistedAudit.CorrelationId);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me/delegations/{subjectUserId}</c> devuelve 404
        /// <c>DELEGATION_NOT_FOUND</c> cuando el actor de <c>sub</c> no tiene delegación activa
        /// (incluso si intenta enviar <c>guardianUserId</c> de un tutor legítimo) o si la delegación fue revocada (T086, T087).
        /// </summary>
        [Fact]
        public async Task GetDelegationReturns404DelegationNotFoundIgnoringSpoofedGuardianUserIdAndRevokedDelegations()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_delegation_spoof_coach",
                userId: @"usr_coach_ana",
                cancellationToken: cancellationToken);

            const string spoofPath = @"/api/v1/identity/me/delegations/usr_player_minor";
            using var spoofRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                $@"{spoofPath}?guardianUserId=usr_tutor_familiar",
                userId: @"usr_coach_ana",
                sessionId: @"ses_delegation_spoof_coach",
                roles: new[] { Constants.Roles.Coach },
                audience: IdentityAudience,
                scope: IdentityScope);
            spoofRequest.Headers.TryAddWithoutValidation(@"X-Guardian-UserId", @"usr_tutor_familiar");
            spoofRequest.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, @"corr-delegation-spoof");

            using var spoofResponse = await host.Client.SendAsync(spoofRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                spoofResponse, MeDelegationTemplate, @"get", HttpStatusCode.NotFound, cancellationToken);
            await AssertIntegrationProblemAsync(
                spoofResponse,
                HttpStatusCode.NotFound,
                DelegationNotFoundCode,
                spoofPath,
                expectedCorrelationId: @"corr-delegation-spoof",
                cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_delegation_tutor_other",
                userId: @"usr_tutor_familiar",
                cancellationToken: cancellationToken);

            const string otherSubjectPath = @"/api/v1/identity/me/delegations/usr_member_active";
            using var otherSubjectRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                otherSubjectPath,
                userId: @"usr_tutor_familiar",
                sessionId: @"ses_delegation_tutor_other",
                roles: new[] { Constants.Roles.Tutor },
                audience: IdentityAudience,
                scope: IdentityScope);
            otherSubjectRequest.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, @"corr-delegation-other");

            using var otherSubjectResponse = await host.Client.SendAsync(otherSubjectRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                otherSubjectResponse,
                HttpStatusCode.NotFound,
                DelegationNotFoundCode,
                otherSubjectPath,
                expectedCorrelationId: @"corr-delegation-other",
                cancellationToken);

            // Revocar la delegación sembrada: pasa a devolver 404 DELEGATION_NOT_FOUND.
            using (var scope = host.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                var seededDelegation = await dbContext.GuardianDelegations.SingleAsync(
                    delegation => delegation.GuardianUserId == @"usr_tutor_familiar"
                        && delegation.SubjectUserId == @"usr_player_minor",
                    cancellationToken);
                seededDelegation.RevokedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            using var revokedRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                spoofPath,
                userId: @"usr_tutor_familiar",
                sessionId: @"ses_delegation_tutor_other",
                roles: new[] { Constants.Roles.Tutor },
                audience: IdentityAudience,
                scope: IdentityScope);
            using var revokedResponse = await host.Client.SendAsync(revokedRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                revokedResponse,
                HttpStatusCode.NotFound,
                DelegationNotFoundCode,
                spoofPath,
                expectedCorrelationId: null,
                cancellationToken);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me/delegations/{subjectUserId}</c> devuelve 401
        /// <c>UNAUTHENTICATED</c> sin credenciales, con sesión revocada o audiencia incorrecta, y 403
        /// <c>FORBIDDEN</c> cuando se invoca con un token de servicio o sin scope <c>identity.api</c> (T086, T087).
        /// </summary>
        [Fact]
        public async Task GetDelegationReturns401ForMissingOrInvalidSessionAnd403ForServiceTokenOrWrongScope()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            const string path = @"/api/v1/identity/me/delegations/usr_player_minor";

            using var anonymousResponse = await host.Client.GetAsync(path, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                anonymousResponse, MeDelegationTemplate, @"get", HttpStatusCode.Unauthorized, cancellationToken);
            await AssertIntegrationProblemAsync(
                anonymousResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                path,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            var now = DateTimeOffset.UtcNow;
            await SeedSessionAsync(
                host.Services,
                sessionId: @"ses_delegation_revoked",
                userId: @"usr_tutor_familiar",
                createdAt: now.AddMinutes(-10),
                expiresAt: now.AddMinutes(20),
                absoluteExpiresAt: now.AddHours(10),
                status: SessionStatus.Revoked,
                cancellationToken: cancellationToken);

            using var revokedSessionRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                path,
                userId: @"usr_tutor_familiar",
                sessionId: @"ses_delegation_revoked",
                roles: new[] { Constants.Roles.Tutor },
                audience: IdentityAudience,
                scope: IdentityScope);
            using var revokedSessionResponse = await host.Client.SendAsync(revokedSessionRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                revokedSessionResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                path,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_delegation_active_auth_check",
                userId: @"usr_tutor_familiar",
                cancellationToken: cancellationToken);

            using var wrongAudienceRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                path,
                userId: @"usr_tutor_familiar",
                sessionId: @"ses_delegation_active_auth_check",
                roles: new[] { Constants.Roles.Tutor },
                audience: @"socios-api",
                scope: IdentityScope);
            using var wrongAudienceResponse = await host.Client.SendAsync(wrongAudienceRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongAudienceResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                path,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            using var wrongScopeRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                path,
                userId: @"usr_tutor_familiar",
                sessionId: @"ses_delegation_active_auth_check",
                roles: new[] { Constants.Roles.Tutor },
                audience: IdentityAudience,
                scope: @"socios.api");
            using var wrongScopeResponse = await host.Client.SendAsync(wrongScopeRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongScopeResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                path,
                expectedCorrelationId: null,
                cancellationToken);

            using var serviceTokenRequest = CreateServiceRequest(
                HttpMethod.Get,
                path,
                clientId: G3ServiceClient,
                permissions: new[] { Constants.Permissions.UserVerify });
            using var serviceTokenResponse = await host.Client.SendAsync(serviceTokenRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                serviceTokenResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                path,
                expectedCorrelationId: null,
                cancellationToken);
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/contacts/lookup</c> devuelve únicamente canales
        /// verificados y consentidos vigentes para <c>club-notification</c>, omite canales no verificados,
        /// no consentidos, revocados, usuarios inactivos e inexistentes, y audita el tamaño de lote sin
        /// filtrar direcciones ni datos sensibles (T086, T087, SC-016, SC-017).
        /// </summary>
        [Fact]
        public async Task PostContactsLookupReturnsOnlyVerifiedConsentedChannelsExcludesUnauthorizedAndAuditsSafely()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            // Revocar el consentimiento de usr_kit_staff para verificar también la exclusión de consentimientos revocados.
            using (var scope = host.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                var kitChannel = await dbContext.ContactChannelConsents.SingleAsync(
                    channel => channel.UserId == @"usr_kit_staff" && channel.Type == @"email",
                    cancellationToken);
                kitChannel.RevokedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            const string correlationId = @"corr-contacts-200";
            var payload = new
            {
                purpose = ClubNotificationPurpose,
                userIds = new[]
                {
                    @"usr_member_active",
                    @"usr_member_unverified_phone",
                    @"usr_sponsor_acme",
                    @"usr_unverified_email",
                    @"usr_kit_staff",
                    @"usr_inactive",
                    @"usr_locked",
                    @"usr_inexistente_99",
                    @"usr_player_minor",
                    @"usr_member_active",
                },
            };

            using var request = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            request.Headers.TryAddWithoutValidation(Constants.Headers.CorrelationId, correlationId);
            request.Content = JsonContent.Create(payload);

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response, ContactsLookupPath, @"post", HttpStatusCode.OK, cancellationToken);
            AssertNoStoreHeader(response);
            Assert.Equal(correlationId, Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId)));

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"sponsor@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"unverified.email@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"kit@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"inactive@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"locked@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"+34600000001", rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var items = document.RootElement.GetProperty(@"items").EnumerateArray().ToList();
            Assert.Equal(3, items.Count);

            // 1. usr_member_active: email y phone verificados y consentidos.
            Assert.Equal(@"usr_member_active", items[0].GetProperty(@"userId").GetString());
            var memberChannels = items[0].GetProperty(@"channels").EnumerateArray().ToList();
            Assert.Equal(2, memberChannels.Count);
            AssertContactChannel(memberChannels[0], @"email", @"member@mock.g1.com");
            AssertContactChannel(memberChannels[1], @"phone", @"+34600000201");

            // 2. usr_member_unverified_phone: solo email (phone tiene verified=false y queda excluido).
            Assert.Equal(@"usr_member_unverified_phone", items[1].GetProperty(@"userId").GetString());
            var partialChannels = items[1].GetProperty(@"channels").EnumerateArray().ToList();
            var onlyVerifiedEmail = Assert.Single(partialChannels);
            AssertContactChannel(onlyVerifiedEmail, @"email", @"unverified.phone@mock.g1.com");

            // 3. usr_player_minor: email verificado y consentido (por su tutor).
            Assert.Equal(@"usr_player_minor", items[2].GetProperty(@"userId").GetString());
            var minorChannels = items[2].GetProperty(@"channels").EnumerateArray().ToList();
            var minorEmail = Assert.Single(minorChannels);
            AssertContactChannel(minorEmail, @"email", @"minor@mock.g1.com");

            // Auditoría: registra tamaño del lote deduplicado (9), nunca direcciones ni identificadores sensibles.
            var auditService = host.Services.GetRequiredService<IAuditService>();
            var serviceEvent = Assert.Single(auditService.List());
            Assert.Equal(Constants.AuditEvents.ContactsLookup, serviceEvent.EventType);
            Assert.Equal(G4ServiceClient, serviceEvent.ActorUserId);
            Assert.Equal(@"batch:9", serviceEvent.TargetId);
            Assert.Equal(@"success", serviceEvent.Result);
            Assert.Equal(correlationId, serviceEvent.CorrelationId);

            var serializedServiceAudit = JsonSerializer.Serialize(auditService.List());
            Assert.DoesNotContain(@"@mock.g1.com", serializedServiceAudit, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"+34600000201", serializedServiceAudit, StringComparison.Ordinal);
            Assert.DoesNotContain(@"usr_member_active", serializedServiceAudit, StringComparison.Ordinal);

            using var verifyScope = host.Services.CreateScope();
            var verifyDbContext = verifyScope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var persistedAudits = await verifyDbContext.AuditEvents.AsNoTracking().ToListAsync(cancellationToken);
            var persistedAudit = Assert.Single(persistedAudits);
            Assert.Equal(AuditEventType.ContactsLookup, persistedAudit.Type);
            Assert.Equal(G4ServiceClient, persistedAudit.ActorId);
            Assert.Equal(@"batch:9", persistedAudit.TargetId);
            Assert.Equal(AuditEventResult.Success, persistedAudit.Result);
            Assert.Equal(correlationId, persistedAudit.CorrelationId);

            var serializedPersistedAudit = JsonSerializer.Serialize(persistedAudits);
            Assert.DoesNotContain(@"@mock.g1.com", serializedPersistedAudit, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"+34600000201", serializedPersistedAudit, StringComparison.Ordinal);
            Assert.DoesNotContain(@"usr_member_active", serializedPersistedAudit, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/contacts/lookup</c> acepta exactamente 100 identificadores
        /// y devuelve 400 <c>INVALID_REQUEST</c> cuando <c>userIds</c> tiene 0 o 101 elementos,
        /// contiene identificadores inválidos o cuando <c>purpose</c> no es <c>club-notification</c> (T086, T087).
        /// </summary>
        [Fact]
        public async Task PostContactsLookupEnforces1To100BatchLimitAndPurposeValidation()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            // Lote límite válido de exactamente 100 userIds.
            var validBatch = new List<string>(100) { @"usr_member_active" };
            for (var index = 1; index < 100; index++)
            {
                validBatch.Add($@"usr_missing_contact_{index:D3}");
            }

            using var maxBatchRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            maxBatchRequest.Content = JsonContent.Create(new
            {
                purpose = ClubNotificationPurpose,
                userIds = validBatch,
            });

            using var maxBatchResponse = await host.Client.SendAsync(maxBatchRequest, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, maxBatchResponse.StatusCode);
            AssertNoStoreHeader(maxBatchResponse);
            using var maxBatchDoc = JsonDocument.Parse(await maxBatchResponse.Content.ReadAsStringAsync(cancellationToken));
            var onlyItem = Assert.Single(maxBatchDoc.RootElement.GetProperty(@"items").EnumerateArray());
            Assert.Equal(@"usr_member_active", onlyItem.GetProperty(@"userId").GetString());

            // 0 elementos -> 400 INVALID_REQUEST.
            using var emptyRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            emptyRequest.Content = JsonContent.Create(new
            {
                purpose = ClubNotificationPurpose,
                userIds = Array.Empty<string>(),
            });
            using var emptyResponse = await host.Client.SendAsync(emptyRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                emptyResponse, ContactsLookupPath, @"post", HttpStatusCode.BadRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                emptyResponse,
                HttpStatusCode.BadRequest,
                InvalidRequestCode,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);

            // 101 elementos -> 400 INVALID_REQUEST.
            using var overLimitRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            overLimitRequest.Content = JsonContent.Create(new
            {
                purpose = ClubNotificationPurpose,
                userIds = Enumerable.Range(1, 101).Select(index => $@"usr_contact_batch_{index:D3}").ToArray(),
            });
            using var overLimitResponse = await host.Client.SendAsync(overLimitRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                overLimitResponse,
                HttpStatusCode.BadRequest,
                InvalidRequestCode,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);

            // purpose inválido -> 400 INVALID_REQUEST.
            using var invalidPurposeRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            invalidPurposeRequest.Content = JsonContent.Create(new
            {
                purpose = @"marketing-campaign",
                userIds = new[] { @"usr_member_active" },
            });
            using var invalidPurposeResponse = await host.Client.SendAsync(invalidPurposeRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                invalidPurposeResponse,
                HttpStatusCode.BadRequest,
                InvalidRequestCode,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);

            // userId mal formado -> 400 INVALID_REQUEST.
            using var invalidIdRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            invalidIdRequest.Content = JsonContent.Create(new
            {
                purpose = ClubNotificationPurpose,
                userIds = new[] { @"not_a_user_id" },
            });
            using var invalidIdResponse = await host.Client.SendAsync(invalidIdRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                invalidIdResponse,
                HttpStatusCode.BadRequest,
                InvalidRequestCode,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/contacts/lookup</c> devuelve 401
        /// <c>UNAUTHENTICATED</c> sin credenciales y 403 <c>FORBIDDEN</c> cuando el token carece
        /// del permiso <c>identity.contacts.read</c>, pertenece a otro servicio o a un usuario humano (T086, T087).
        /// </summary>
        [Fact]
        public async Task PostContactsLookupReturns401WithoutCredentialsAnd403WithoutContactsReadPermission()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            var payload = new
            {
                purpose = ClubNotificationPurpose,
                userIds = new[] { @"usr_member_active" },
            };

            using var anonymousRequest = new HttpRequestMessage(HttpMethod.Post, ContactsLookupPath)
            {
                Content = JsonContent.Create(payload),
            };
            using var anonymousResponse = await host.Client.SendAsync(anonymousRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                anonymousResponse, ContactsLookupPath, @"post", HttpStatusCode.Unauthorized, cancellationToken);
            await AssertIntegrationProblemAsync(
                anonymousResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            using var wrongClientRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G3ServiceClient,
                permissions: new[] { Constants.Permissions.ContactsRead });
            wrongClientRequest.Content = JsonContent.Create(payload);
            using var wrongClientResponse = await host.Client.SendAsync(wrongClientRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongClientResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);

            using var wrongPermissionRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                permissions: new[] { Constants.Permissions.UserVerify });
            wrongPermissionRequest.Content = JsonContent.Create(payload);
            using var wrongPermissionResponse = await host.Client.SendAsync(wrongPermissionRequest, cancellationToken);
            await ContractResponseAssertions.MatchesAsync(
                wrongPermissionResponse, ContactsLookupPath, @"post", HttpStatusCode.Forbidden, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongPermissionResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);

            using var wrongAudienceRequest = CreateServiceRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                clientId: G4ServiceClient,
                audience: @"g4-api",
                permissions: new[] { Constants.Permissions.ContactsRead });
            wrongAudienceRequest.Content = JsonContent.Create(payload);
            using var wrongAudienceResponse = await host.Client.SendAsync(wrongAudienceRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                wrongAudienceResponse,
                HttpStatusCode.Unauthorized,
                Constants.ErrorCodes.IntegrationUnauthenticated,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken,
                expectWwwAuthenticate: true);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_contacts_human_caller",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            using var humanRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                ContactsLookupPath,
                userId: @"usr_admin_club",
                sessionId: @"ses_contacts_human_caller",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[] { Constants.Permissions.ContactsRead },
                audience: IdentityAudience,
                scope: IdentityScope);
            humanRequest.Content = JsonContent.Create(payload);
            using var humanResponse = await host.Client.SendAsync(humanRequest, cancellationToken);
            await AssertIntegrationProblemAsync(
                humanResponse,
                HttpStatusCode.Forbidden,
                Constants.ErrorCodes.IntegrationForbidden,
                ContactsLookupPath,
                expectedCorrelationId: null,
                cancellationToken);
        }

        private static async Task AssertIntegrationProblemAsync(
            HttpResponseMessage response,
            HttpStatusCode expectedStatus,
            string expectedCode,
            string expectedInstance,
            string? expectedCorrelationId,
            CancellationToken cancellationToken,
            bool expectWwwAuthenticate = false)
        {
            Assert.Equal(expectedStatus, response.StatusCode);
            Assert.Equal(Constants.ContentTypes.ProblemJson, response.Content.Headers.ContentType?.MediaType);
            AssertNoStoreHeader(response);

            var correlationHeader = Assert.Single(response.Headers.GetValues(Constants.Headers.CorrelationId));
            Assert.False(String.IsNullOrWhiteSpace(correlationHeader));
            if (!String.IsNullOrWhiteSpace(expectedCorrelationId))
            {
                Assert.Equal(expectedCorrelationId, correlationHeader);
            }

            if (expectWwwAuthenticate)
            {
                Assert.True(response.Headers.TryGetValues(@"WWW-Authenticate", out var authValues));
                Assert.Contains(@"Bearer", Assert.Single(authValues), StringComparison.Ordinal);
            }

            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = problem.RootElement;
            Assert.Equal((int)expectedStatus, root.GetProperty(@"status").GetInt32());
            Assert.Equal(expectedCode, root.GetProperty(@"code").GetString());
            Assert.Equal(expectedInstance, root.GetProperty(@"instance").GetString());
            Assert.False(String.IsNullOrWhiteSpace(root.GetProperty(@"type").GetString()));
            Assert.False(String.IsNullOrWhiteSpace(root.GetProperty(@"title").GetString()));
            Assert.False(String.IsNullOrWhiteSpace(root.GetProperty(@"detail").GetString()));
            Assert.False(String.IsNullOrWhiteSpace(root.GetProperty(@"traceId").GetString()));
        }

        private static void AssertContactChannel(
            JsonElement channel,
            string expectedType,
            string expectedAddress)
        {
            Assert.Equal(expectedType, channel.GetProperty(@"type").GetString());
            Assert.Equal(expectedAddress, channel.GetProperty(@"address").GetString());
            Assert.True(channel.GetProperty(@"verified").GetBoolean());
            Assert.NotEqual(default, channel.GetProperty(@"consentedAt").GetDateTimeOffset());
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
            IEnumerable<string>? permissions = null,
            string? clientId = null,
            string? audience = null,
            string? scope = null)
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

            if (!String.IsNullOrWhiteSpace(clientId))
            {
                request.Headers.TryAddWithoutValidation(TestClientIdHeader, clientId);
            }

            if (!String.IsNullOrWhiteSpace(audience))
            {
                request.Headers.TryAddWithoutValidation(TestAudienceHeader, audience);
            }

            if (!String.IsNullOrWhiteSpace(scope))
            {
                request.Headers.TryAddWithoutValidation(TestScopeHeader, scope);
            }

            return request;
        }

        private static HttpRequestMessage CreateServiceRequest(
            HttpMethod method,
            string path,
            string clientId,
            IEnumerable<string>? permissions = null,
            string? audience = IdentityAudience,
            string? scope = IdentityScope)
        {
            return CreateAuthenticatedRequest(
                method,
                path,
                userId: clientId,
                sessionId: null,
                roles: null,
                permissions: permissions,
                clientId: clientId,
                audience: audience,
                scope: scope);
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

            builder.Configure().ConfigureIdentityHost(services => services.AddIdentityPersistence($@"IdentityEndpointsTests_{Guid.NewGuid():N}"));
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
            builder.WebHost.UseUrls(@"http://127.0.0.1:0");

            var app = builder.Build();

            await app.UseMiddlewaresAsync(cancellationToken);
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

                if (Request.Headers.TryGetValue(TestClientIdHeader, out var clientIdValues))
                {
                    var clientId = clientIdValues.ToString().Trim();
                    if (!String.IsNullOrWhiteSpace(clientId))
                    {
                        claims.Add(new Claim(Constants.Claims.ClientId, clientId));
                    }
                }

                AddDelimitedClaims(claims, Constants.Claims.Audience, TestAudienceHeader);

                if (Request.Headers.TryGetValue(TestScopeHeader, out var scopeValues))
                {
                    var scope = scopeValues.ToString().Trim();
                    if (!String.IsNullOrWhiteSpace(scope))
                    {
                        claims.Add(new Claim(Constants.Claims.Scope, scope));
                    }
                }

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
