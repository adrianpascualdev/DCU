using System.Security.Claims;
using System.Text.Json;

using G1.Identity.Mock;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Filters;
using G1.Identity.Mock.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using OpenIddict.Abstractions;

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
