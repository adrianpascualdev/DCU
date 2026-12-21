using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

using G1.Identity.Mock;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Endpoints;
using G1.Identity.Mock.Filters;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using SessionSettings = G1.Identity.Mock.Settings.SessionOptions;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Verifica la denegación por defecto y los errores estables de autorización.
    /// </summary>
    public sealed class AuthorizationTests
    {
        [Theory]
        [InlineData(Constants.Permissions.UserSummaryRead)]
        [InlineData(Constants.Permissions.UserLookup)]
        [InlineData(Constants.Permissions.IdentityAdmin)]
        public void ExplicitKnownPermissionIsGranted(string permission)
        {
            var principal = CreatePrincipal(permission);

            Assert.True(PermissionPolicies.IsGranted(principal, permission));
        }

        [Theory]
        [InlineData(Constants.Permissions.UserSummaryRead)]
        [InlineData("g2.teams.manage")]
        [InlineData("")]
        public void MissingOrUnknownPermissionIsDenied(string permission)
        {
            var principal = CreatePrincipal(Constants.Permissions.UserLookup);

            Assert.False(PermissionPolicies.IsGranted(principal, permission));
        }

        [Fact]
        public void JsonArrayClaimsAreSupportedWithoutGrantingUnknownCodes()
        {
            var identity = new ClaimsIdentity(
                new[]
                {
                    new Claim(
                        Constants.Claims.Permissions,
                        "[\"identity.users.lookup\",\"unknown.permission\"]"),
                },
                authenticationType: @"test");
            var principal = new ClaimsPrincipal(identity);

            Assert.True(PermissionPolicies.IsGranted(principal, Constants.Permissions.UserLookup));
            Assert.False(PermissionPolicies.IsGranted(principal, @"unknown.permission"));
        }

        [Fact]
        public void RolesAloneNeverGrantPermissionsToAnApi()
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(OpenIddictConstants.Claims.Role, Constants.Roles.SportsManager),
                    new Claim(Constants.Claims.Roles, Constants.Roles.ClubAdmin),
                ], @"test"));

            Assert.False(PermissionPolicies.IsGranted(principal, Constants.Permissions.UserLookup));
            Assert.False(PermissionPolicies.IsGranted(principal, Constants.Permissions.UserSummaryRead));
            Assert.False(PermissionPolicies.IsGranted(principal, Constants.Permissions.IdentityAdmin));
        }

        [Fact]
        public void ExplicitPermissionGrantsAccessEvenWhenRoleDoesNot()
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(Constants.Claims.Roles, Constants.Roles.Coach),
                    new Claim(Constants.Claims.Permissions, Constants.Permissions.UserLookup),
                ], @"test"));

            Assert.True(PermissionPolicies.IsGranted(principal, Constants.Permissions.UserLookup));
            Assert.False(PermissionPolicies.IsGranted(principal, Constants.Permissions.UserSummaryRead));
        }

        [Fact]
        public async Task RevokingDirectPermissionDoesNotRewriteIssuedJwtOrRevokeSession()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddIdentityPersistence($"AuthorizationRevocation_{Guid.NewGuid():N}");
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            await db.Database.EnsureCreatedAsync(cancellationToken);
            await SeedData.EnsureSeedDataAsync(db, cancellationToken);
            var assignments = scope.ServiceProvider.GetRequiredService<IUserPermissionAssignmentService>();

            const string userId = "usr_admin_club";
            const string sessionId = "ses_permission_revocation";
            const string refreshId = "rft_permission_revocation";
            var sessions = new SessionService(Options.Create(new SessionSettings
            {
                IdleTimeout = TimeSpan.FromMinutes(30),
                AbsoluteTimeout = TimeSpan.FromHours(12),
            }), TimeProvider.System);
            sessions.Create(sessionId, userId, "cli_mock_spa", ["mock_persona"], "Test");
            Assert.True(sessions.LinkRefreshToken(sessionId, refreshId));

            using var rsa = RSA.Create(2048);
            var signingKey = new RsaSecurityKey(rsa);
            var handler = new JsonWebTokenHandler();
            var validation = new TokenValidationParameters
            {
                ValidIssuer = "https://identity.test",
                ValidAudience = "identity-api",
                IssuerSigningKey = signingKey,
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
            };

            string IssueToken(IEnumerable<string> permissions) => handler.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = validation.ValidIssuer,
                Audience = validation.ValidAudience,
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256),
                Subject = new ClaimsIdentity(
                    [new Claim(Constants.Claims.Subject, userId),
                     ..permissions.Select(permission => new Claim(Constants.Claims.Permissions, permission))]),
            });

            var before = await assignments.GetActivePermissionsAsync(userId, cancellationToken);
            Assert.Contains(Constants.Permissions.IdentityAdmin, before);
            var issuedToken = IssueToken(before);

            var revoked = await assignments.RevokeAsync(userId, Constants.Permissions.IdentityAdmin,
                userId, "corr-authorization-revoke", cancellationToken);
            Assert.True(revoked.Succeeded);
            var after = await assignments.GetActivePermissionsAsync(userId, cancellationToken);
            Assert.DoesNotContain(Constants.Permissions.IdentityAdmin, after);

            var oldValidation = await handler.ValidateTokenAsync(issuedToken, validation);
            Assert.True(oldValidation.IsValid);
            Assert.True(PermissionPolicies.IsGranted(
                new ClaimsPrincipal(oldValidation.ClaimsIdentity), Constants.Permissions.IdentityAdmin));

            var nextValidation = await handler.ValidateTokenAsync(IssueToken(after), validation);
            Assert.True(nextValidation.IsValid);
            Assert.False(PermissionPolicies.IsGranted(
                new ClaimsPrincipal(nextValidation.ClaimsIdentity), Constants.Permissions.IdentityAdmin));
            Assert.True(sessions.IsRefreshTokenActive(sessionId, refreshId));
            Assert.Single(sessions.ListActive(userId));
        }

        [Theory]
        [InlineData("g3-service", Constants.Permissions.UserVerify)]
        [InlineData("g4-service", Constants.Permissions.ContactsRead)]
        public void IntegrationServiceNeedsItsOwnPermissionAndIdentityAudience(string clientId, string permission)
        {
            var principal = CreateServicePrincipal(clientId, permission);

            Assert.True(PermissionPolicies.IsServiceGranted(principal, permission));
            Assert.False(PermissionPolicies.IsGranted(principal, Constants.Permissions.UserLookup));
        }

        [Theory]
        [InlineData("g3-service", Constants.Permissions.ContactsRead)]
        [InlineData("g4-service", Constants.Permissions.UserVerify)]
        [InlineData("g4-web", Constants.Permissions.ContactsRead)]
        public void ServiceCannotBorrowAnotherClientsPermission(string clientId, string permission)
        {
            Assert.False(PermissionPolicies.IsServiceGranted(
                CreateServicePrincipal(clientId, permission), permission));
        }

        [Fact]
        public void ServicePermissionFailsClosedForWrongAudienceScopeAndSessionClaims()
        {
            var wrongAudience = CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify,
                audience: "socios-api");
            var wrongScope = CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify,
                scope: "socios.api");
            var multipleAudiences = CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify,
                audience: "[\"identity-api\",\"socios-api\"]");
            var session = CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify,
                extraClaim: new Claim(Constants.Claims.SessionId, "ses_1"));
            var role = CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify,
                extraClaim: new Claim("role", "club_admin"));
            var extraPermission = CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify,
                extraClaim: new Claim(Constants.Claims.Permissions, Constants.Permissions.UserLookup));

            Assert.False(PermissionPolicies.IsServiceGranted(wrongAudience, Constants.Permissions.UserVerify));
            Assert.False(PermissionPolicies.IsServiceGranted(wrongScope, Constants.Permissions.UserVerify));
            Assert.False(PermissionPolicies.IsServiceGranted(multipleAudiences, Constants.Permissions.UserVerify));
            Assert.False(PermissionPolicies.IsServiceGranted(session, Constants.Permissions.UserVerify));
            Assert.False(PermissionPolicies.IsServiceGranted(role, Constants.Permissions.UserVerify));
            Assert.False(PermissionPolicies.IsServiceGranted(extraPermission, Constants.Permissions.UserVerify));
        }

        [Fact]
        public void ServicePermissionCannotBeUsedByUserOrUnrecognizedPermission()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(Constants.Claims.Subject, "usr_1"),
                new Claim(Constants.Claims.Audience, "identity-api"),
                new Claim(Constants.Claims.Scope, "identity.api"),
                new Claim(Constants.Claims.Permissions, Constants.Permissions.UserVerify),
            ], "test"));

            Assert.False(PermissionPolicies.IsServiceGranted(user, Constants.Permissions.UserVerify));
            Assert.False(PermissionPolicies.IsServiceGranted(
                CreateServicePrincipal("g3-service", "identity.admin"), "identity.admin"));
        }

        [Theory]
        [InlineData(Constants.ErrorCodes.UserNotFound, StatusCodes.Status404NotFound)]
        [InlineData(Constants.ErrorCodes.RequestInvalid, StatusCodes.Status400BadRequest)]
        public void NonAuthorizationErrorsKeepTheirDocumentedStatusAndStableCode(
            string errorCode,
            int expectedStatus)
        {
            Assert.Equal(expectedStatus, ErrorMapping.GetStatusCode(errorCode));
            Assert.Equal(errorCode, ErrorMapping.NormalizeErrorCode(errorCode));
        }

        [Fact]
        public async Task MissingSessionProducesStableUnauthorizedProblem()
        {
            var problem = await ExecuteAuthorizationFailureAsync(PolicyAuthorizationResult.Challenge());

            Assert.Equal(StatusCodes.Status401Unauthorized, problem.StatusCode);
            Assert.Equal(Constants.ErrorCodes.SessionRequired, problem.Code);
            Assert.Equal(Constants.Headers.NoStore, problem.CacheControl);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task RejectedBearerOrSessionCookieProducesSessionInvalid(bool bearer, bool cookie)
        {
            var problem = await ExecuteAuthorizationFailureAsync(
                PolicyAuthorizationResult.Challenge(), bearer, cookie);

            Assert.Equal(StatusCodes.Status401Unauthorized, problem.StatusCode);
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, problem.Code);
            Assert.Equal(Constants.Headers.NoStore, problem.CacheControl);
        }

        [Fact]
        public async Task MissingPermissionProducesStableForbiddenProblem()
        {
            var problem = await ExecuteAuthorizationFailureAsync(PolicyAuthorizationResult.Forbid());

            Assert.Equal(StatusCodes.Status403Forbidden, problem.StatusCode);
            Assert.Equal(Constants.ErrorCodes.PermissionDenied, problem.Code);
            Assert.Equal(Constants.Headers.NoStore, problem.CacheControl);
        }

        [Theory]
        [InlineData("api/v1/identity/users/{userId}/verification")]
        [InlineData("api/v1/identity/me/delegations/{subjectUserId}")]
        [InlineData("api/v1/identity/contacts/lookup")]
        public async Task IntegrationEndpointsUseTheirContractErrors(string route)
        {
            var missing = await ExecuteAuthorizationFailureAsync(
                PolicyAuthorizationResult.Challenge(), route: route);
            Assert.Equal(StatusCodes.Status401Unauthorized, missing.StatusCode);
            Assert.Equal(Constants.ErrorCodes.IntegrationUnauthenticated, missing.Code);
            Assert.Equal(Constants.ErrorTypes.IntegrationUnauthenticated, missing.Type);
            Assert.Equal("No autenticado", missing.Title);
            Assert.Equal("Falta el token o no es válido para este recurso.", missing.Detail);
            Assert.Equal("Bearer error=\"invalid_token\"", missing.WwwAuthenticate);
            Assert.StartsWith("application/problem+json", missing.ContentType);
            Assert.Equal(Constants.Headers.NoStore, missing.CacheControl);

            var forbidden = await ExecuteAuthorizationFailureAsync(
                PolicyAuthorizationResult.Forbid(), route: route,
                user: CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify));
            Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
            Assert.Equal(Constants.ErrorCodes.IntegrationForbidden, forbidden.Code);
            Assert.Equal(Constants.ErrorTypes.IntegrationForbidden, forbidden.Type);
            Assert.Equal("Permiso insuficiente", forbidden.Title);
            Assert.Equal("El token no concede el permiso necesario.", forbidden.Detail);
            Assert.Equal("", forbidden.WwwAuthenticate);
            Assert.Equal(Constants.Headers.NoStore, forbidden.CacheControl);
        }

        [Theory]
        [InlineData("api/v1/identity/users/{userId}/verification")]
        [InlineData("api/v1/identity/contacts/lookup")]
        public async Task IntegrationWrongAudienceIsUnauthenticated(string route)
        {
            var problem = await ExecuteAuthorizationFailureAsync(PolicyAuthorizationResult.Forbid(),
                bearer: true, route: route,
                user: CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify, audience: "socios-api"));

            Assert.Equal(StatusCodes.Status401Unauthorized, problem.StatusCode);
            Assert.Equal(Constants.ErrorCodes.IntegrationUnauthenticated, problem.Code);
            Assert.Equal("Bearer error=\"invalid_token\"", problem.WwwAuthenticate);
        }

        [Fact]
        public async Task MeRejectsServiceButClassifiesWrongBearerAudienceAsInvalidSession()
        {
            var service = await ExecuteAuthorizationFailureAsync(PolicyAuthorizationResult.Forbid(),
                bearer: true, route: "api/v1/identity/me",
                user: CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify));
            Assert.Equal(StatusCodes.Status403Forbidden, service.StatusCode);
            Assert.Equal(Constants.ErrorCodes.PermissionDenied, service.Code);

            var invalidAudience = await ExecuteAuthorizationFailureAsync(PolicyAuthorizationResult.Forbid(),
                bearer: true, route: "api/v1/identity/me",
                user: CreateServicePrincipal("g3-service", Constants.Permissions.UserVerify, audience: "socios-api"));
            Assert.Equal(StatusCodes.Status401Unauthorized, invalidAudience.StatusCode);
            Assert.Equal(Constants.ErrorCodes.SessionInvalid, invalidAudience.Code);
        }

        [Fact]
        public async Task ForbiddenRequestIsAuditedWithoutRequestParametersOrCredentials()
        {
            var audit = new AuditService(TimeProvider.System);
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(Constants.Claims.Subject, @"usr_1")], @"test"));

            var problem = await ExecuteAuthorizationFailureAsync(
                PolicyAuthorizationResult.Forbid(), auditService: audit, user: principal);

            Assert.Equal(Constants.ErrorCodes.PermissionDenied, problem.Code);
            var entry = Assert.Single(audit.List());
            Assert.Equal(@"access_denied", entry.EventType);
            Assert.Equal(@"usr_1", entry.ActorUserId);
            Assert.Equal(@"authorization", entry.TargetId);
            Assert.Equal(@"denied", entry.Result);
            Assert.Equal(@"correlacion-autorizacion", entry.CorrelationId);
            Assert.NotEqual(default, entry.OccurredAt);
        }

        [Fact]
        public void BearerHeaderCannotBypassAntiforgeryWhenSessionCookieIsPresent()
        {
            var context = new DefaultHttpContext();
            context.Request.Headers.Authorization = @"Bearer token-falso";
            context.Request.Headers.Cookie = $@"{Constants.Antiforgery.SessionCookieName}=sesion";

            Assert.True(CookieAntiforgeryFilter.RequiresValidation(context.Request));
        }

        [Fact]
        public void BearerWithoutSessionCookieDoesNotRequireAntiforgery()
        {
            var context = new DefaultHttpContext();
            context.Request.Headers.Authorization = @"Bearer token";

            Assert.False(CookieAntiforgeryFilter.RequiresValidation(context.Request));
        }

        private static ClaimsPrincipal CreatePrincipal(string permission)
        {
            var identity = new ClaimsIdentity(
                new[] { new Claim(Constants.Claims.Permissions, permission) },
                authenticationType: @"test");
            return new ClaimsPrincipal(identity);
        }

        private static ClaimsPrincipal CreateServicePrincipal(
            string clientId, string permission, string audience = "identity-api",
            string scope = "identity.api", Claim? extraClaim = null)
        {
            var claims = new List<Claim>
            {
                new(Constants.Claims.Subject, clientId),
                new(Constants.Claims.ClientId, clientId),
                new(Constants.Claims.Audience, audience),
                new(Constants.Claims.Scope, scope),
                new(Constants.Claims.Permissions, permission),
            };
            if (extraClaim is not null)
            {
                claims.Add(extraClaim);
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        private static async Task<(int StatusCode, string Code, string CacheControl,
            string Type, string Title, string Detail, string WwwAuthenticate, string ContentType)> ExecuteAuthorizationFailureAsync(
            PolicyAuthorizationResult result, bool bearer = false, bool cookie = false,
            AuditService? auditService = null, ClaimsPrincipal? user = null, string? route = null)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = @"/api/v1/identity/catalog/roles";
            if (route is not null)
            {
                context.SetEndpoint(new RouteEndpointBuilder(
                    _ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0).Build());
                context.Request.Path = "/" + route.Replace("{userId}", "usr_1")
                    .Replace("{subjectUserId}", "usr_2");
            }
            if (user is not null)
            {
                context.User = user;
            }
            if (bearer)
            {
                context.Request.Headers.Authorization = @"Bearer token-invalido";
            }
            if (cookie)
            {
                context.Request.Headers.Cookie = $@"{Constants.Antiforgery.SessionCookieName}=sesion-invalida";
            }
            context.Response.Body = new MemoryStream();
            context.Items[Constants.HttpItems.CorrelationId] = @"correlacion-autorizacion";

            var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            await PermissionPolicies.CreateResultHandler(auditService).HandleAsync(
                _ => Task.CompletedTask,
                context,
                policy,
                result);

            context.Response.Body.Position = 0;
            using var document = await JsonDocument.ParseAsync(
                context.Response.Body,
                cancellationToken: TestContext.Current.CancellationToken);
            var code = document.RootElement.GetProperty(@"code").GetString()
                ?? throw new InvalidOperationException(@"La respuesta no contiene un código de error.");

            var root = document.RootElement;
            return (context.Response.StatusCode, code,
                context.Response.Headers[Constants.Headers.CacheControl].ToString(),
                root.GetProperty("type").GetString() ?? "",
                root.GetProperty("title").GetString() ?? "",
                root.GetProperty("detail").GetString() ?? "",
                context.Response.Headers.WWWAuthenticate.ToString(),
                context.Response.ContentType ?? "");
        }
    }
}
