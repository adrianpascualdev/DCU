using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using G1.Identity.Mock;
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
using YamlDotNet.RepresentationModel;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Pruebas de contrato para verificar el aislamiento de datos de contacto en la versión 1.0.0
    /// conforme a D-017, SC-012 y FR-057 (T071).
    /// </summary>
    public sealed class ContactIsolationTests
    {
        private const string MePath = @"/api/v1/identity/me";
        private const string UserSummaryTemplate = @"/api/v1/identity/users/{userId}/summary";
        private const string UserLookupPath = @"/api/v1/identity/users/lookup";
        private const string UserInfoPath = @"/connect/userinfo";
        private const string DiscoveryPath = @"/.well-known/openid-configuration";
        private const string TestAuthScheme = @"TestContactIsolation";
        private const string TestUserIdHeader = @"X-Test-UserId";
        private const string TestSessionIdHeader = @"X-Test-SessionId";
        private const string TestRolesHeader = @"X-Test-Roles";
        private const string TestPermissionsHeader = @"X-Test-Permissions";
        private const string SyntheticMinorPhone = @"600000099";

        private static readonly string[] ForbiddenContactPathSegments =
        {
            @"contact",
            @"contacto",
            @"phone",
            @"telefono",
            @"email",
            @"tutor",
            @"guardian",
        };

        private static readonly string[] ForbiddenThirdPartySummaryProperties =
        {
            @"email",
            @"emailVerified",
            @"email_verified",
            @"phone",
            @"phoneNumber",
            @"phone_number",
            @"phoneVerified",
            @"phone_verified",
            @"tutor",
            @"tutorId",
            @"tutorName",
            @"tutorEmail",
            @"tutorPhone",
            @"guardian",
            @"guardianId",
            @"contact",
            @"contacts",
            @"isMinor",
        };

        private static readonly string[] ForbiddenSelfServiceContactProperties =
        {
            @"phone",
            @"phoneNumber",
            @"phone_number",
            @"phone_verified",
            @"tutor",
            @"tutorId",
            @"tutorEmail",
            @"tutorPhone",
            @"guardian",
            @"guardianId",
            @"contact",
            @"contacts",
            @"users",
        };

        private static readonly string[] HttpMethods =
        {
            @"get",
            @"post",
            @"put",
            @"delete",
            @"patch",
        };

        /// <summary>
        /// Verifica en <c>openapi.v1.yaml</c> que la versión 1.0.0 no declara ningún endpoint de consulta
        /// de contactos ajenos ni publica el scope o claim <c>phone</c> (D-017, SC-012 y FR-057).
        /// </summary>
        [Fact]
        public void OpenApiContractDoesNotDeclareThirdPartyContactEndpointsOrPhoneScope()
        {
            var contract = LoadContract();
            Assert.Equal(@"1.0.0", Scalar(contract, @"info", @"version"));

            var paths = Map(contract, @"paths");
            Assert.DoesNotContain(@"/api/v1/identity/contacts/lookup", paths.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"/api/v1/identity/contacts", paths.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"/api/v1/identity/users/{userId}/contacts", paths.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"/api/v1/identity/users/{userId}/contact", paths.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"/users/{userId}/contacts", paths.Keys, StringComparer.OrdinalIgnoreCase);

            foreach (var pathEntry in paths)
            {
                foreach (var forbiddenSegment in ForbiddenContactPathSegments)
                {
                    Assert.DoesNotContain(forbiddenSegment, pathEntry.Key, StringComparison.OrdinalIgnoreCase);
                }

                var pathMethods = Map(pathEntry.Value);
                foreach (var methodEntry in pathMethods)
                {
                    if (!HttpMethods.Contains(methodEntry.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var operationId = Scalar(Map(methodEntry.Value), @"operationId");
                    Assert.DoesNotContain(@"contact", operationId, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(@"phone", operationId, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(@"tutor", operationId, StringComparison.OrdinalIgnoreCase);
                }
            }

            var discoveryExample = Map(
                contract,
                @"paths",
                DiscoveryPath,
                @"get",
                @"responses",
                @"200",
                @"content",
                Constants.ContentTypes.Json,
                @"examples",
                @"default",
                @"value");

            var supportedScopes = Sequence(discoveryExample[@"scopes_supported"])
                .Select(item => Scalar(item))
                .ToArray();
            Assert.DoesNotContain(@"phone", supportedScopes, StringComparer.OrdinalIgnoreCase);

            var supportedClaims = Sequence(discoveryExample[@"claims_supported"])
                .Select(item => Scalar(item))
                .ToArray();
            Assert.DoesNotContain(@"phone", supportedClaims, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"phone_number", supportedClaims, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"phone_number_verified", supportedClaims, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Verifica en <c>openapi.v1.yaml</c> que los esquemas <c>UserSummary</c>, <c>LookupResponse</c>
        /// y <c>LookupRequest</c> no declaran propiedades <c>email</c>, <c>phone</c> ni datos de tutor (D-017 y FR-057).
        /// </summary>
        [Fact]
        public void OpenApiSummaryAndLookupSchemasDoNotDeclareContactOrTutorProperties()
        {
            var contract = LoadContract();
            var schemas = Map(contract, @"components", @"schemas");

            var userSummary = Map(schemas[@"UserSummary"]);
            var userSummaryProperties = Map(userSummary[@"properties"]);
            var userSummaryPropertyNames = userSummaryProperties.Keys
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { @"active", @"displayName", @"roles", @"userId" }, userSummaryPropertyNames);

            var userSummaryRequired = Sequence(userSummary[@"required"])
                .Select(item => Scalar(item))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { @"active", @"displayName", @"roles", @"userId" }, userSummaryRequired);

            foreach (var forbiddenProperty in ForbiddenThirdPartySummaryProperties)
            {
                Assert.False(
                    userSummaryProperties.ContainsKey(forbiddenProperty),
                    $@"El esquema UserSummary no debe declarar la propiedad '{forbiddenProperty}'.");
            }

            var lookupResponse = Map(schemas[@"LookupResponse"]);
            var lookupResponseProperties = Map(lookupResponse[@"properties"]);
            var lookupResponsePropertyNames = lookupResponseProperties.Keys
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { @"missing", @"users" }, lookupResponsePropertyNames);

            var lookupUsersItems = Map(lookupResponseProperties[@"users"], @"items");
            Assert.Equal(@"#/components/schemas/UserSummary", Scalar(lookupUsersItems, @"$ref"));

            foreach (var forbiddenProperty in ForbiddenThirdPartySummaryProperties)
            {
                Assert.False(
                    lookupResponseProperties.ContainsKey(forbiddenProperty),
                    $@"El esquema LookupResponse no debe declarar la propiedad '{forbiddenProperty}'.");
            }

            var lookupRequestProperties = Map(schemas[@"LookupRequest"], @"properties");
            Assert.Equal(new[] { @"userIds" }, lookupRequestProperties.Keys.ToArray());
        }

        /// <summary>
        /// Verifica en <c>openapi.v1.yaml</c> que <c>/connect/userinfo</c> y <c>/api/v1/identity/me</c>
        /// no aceptan parámetros de usuario ajeno, exigen autenticación y restringen sus esquemas
        /// a los datos propios sin exponer <c>phone</c> ni datos de terceros (D-017, SC-012 y FR-057).
        /// </summary>
        [Fact]
        public void OpenApiUserInfoAndMeDefinitionsRestrictResponsesToAuthenticatedUserWithoutPhoneOrForeignUserId()
        {
            var contract = LoadContract();
            var schemas = Map(contract, @"components", @"schemas");

            var userInfoGet = Map(contract, @"paths", UserInfoPath, @"get");
            Assert.Equal(@"getUserInfo", Scalar(userInfoGet, @"operationId"));
            Assert.False(
                userInfoGet.ContainsKey(@"parameters"),
                @"La operación GET /connect/userinfo no debe declarar parámetros para consultar otros usuarios.");

            var userInfoSecurity = Sequence(userInfoGet[@"security"])
                .SelectMany(entry => Map(entry).Keys)
                .ToArray();
            Assert.Contains(@"bearerAuth", userInfoSecurity, StringComparer.Ordinal);

            var userInfoOkResponse = Map(userInfoGet[@"responses"], @"200");
            var userInfoCacheControl = Map(userInfoOkResponse[@"headers"], Constants.Headers.CacheControl, @"schema");
            Assert.Equal(Constants.Headers.NoStore, Scalar(userInfoCacheControl, @"const"));

            var userInfoSchemaRef = Map(userInfoOkResponse[@"content"], Constants.ContentTypes.Json, @"schema");
            Assert.Equal(@"#/components/schemas/UserInfoResponse", Scalar(userInfoSchemaRef, @"$ref"));

            var userInfoResponse = Map(schemas[@"UserInfoResponse"]);
            var userInfoRequired = Sequence(userInfoResponse[@"required"])
                .Select(item => Scalar(item))
                .ToArray();
            Assert.Equal(new[] { @"sub" }, userInfoRequired);

            var userInfoProperties = Map(userInfoResponse[@"properties"]);
            var userInfoPropertyNames = userInfoProperties.Keys
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { @"email", @"email_verified", @"name", @"sub" }, userInfoPropertyNames);

            foreach (var forbiddenProperty in ForbiddenSelfServiceContactProperties)
            {
                Assert.False(
                    userInfoProperties.ContainsKey(forbiddenProperty),
                    $@"El esquema UserInfoResponse no debe declarar la propiedad '{forbiddenProperty}'.");
            }

            var meGet = Map(contract, @"paths", MePath, @"get");
            Assert.Equal(@"getCurrentIdentity", Scalar(meGet, @"operationId"));
            Assert.False(
                meGet.ContainsKey(@"parameters"),
                @"La operación GET /api/v1/identity/me no debe declarar parámetros para consultar otros usuarios.");

            var meResponseProperties = Map(schemas[@"MeResponse"], @"properties");
            foreach (var forbiddenProperty in ForbiddenSelfServiceContactProperties)
            {
                Assert.False(
                    meResponseProperties.ContainsKey(forbiddenProperty),
                    $@"El esquema MeResponse no debe declarar la propiedad '{forbiddenProperty}'.");
            }
        }

        /// <summary>
        /// Verifica en un host de pruebas aislado que las rutas hipotéticas de consulta de contactos ajenos
        /// devuelven 404 Not Found incluso para un administrador autenticado con todos los permisos de G1.
        /// </summary>
        /// <param name="httpMethod">Método HTTP enviado en la petición.</param>
        /// <param name="path">Ruta de consulta de contacto ajeno a comprobar.</param>
        [Theory]
        [InlineData(@"GET", @"/api/v1/identity/contacts")]
        [InlineData(@"GET", @"/api/v1/identity/users/usr_player_minor/contacts")]
        [InlineData(@"GET", @"/api/v1/identity/users/usr_member_unverified_phone/contacts")]
        [InlineData(@"GET", @"/api/v1/identity/users/usr_player_minor/contact")]
        [InlineData(@"GET", @"/api/v1/identity/users/usr_player_minor/tutor")]
        [InlineData(@"GET", @"/users/usr_player_minor/contacts")]
        public async Task ThirdPartyContactRoutesReturn404NotFoundEvenForClubAdmin(string httpMethod, string path)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_contact_route_admin",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            var method = new HttpMethod(httpMethod);
            using var request = CreateAuthenticatedRequest(
                method,
                path,
                userId: @"usr_admin_club",
                sessionId: @"ses_contact_route_admin",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[]
                {
                    Constants.Permissions.IdentityAdmin,
                    Constants.Permissions.UserSummaryRead,
                    Constants.Permissions.UserLookup,
                });

            if (method == HttpMethod.Post)
            {
                request.Content = JsonContent.Create(new
                {
                    userIds = new[] { @"usr_player_minor", @"usr_member_unverified_phone" },
                });
            }

            using var response = await host.Client.SendAsync(request, cancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000001", rawBody, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifica que el endpoint intergrupal 2.0.0 <c>/api/v1/identity/contacts/lookup</c>
        /// permanece inaccesible para usuarios humanos (incluso <c>club_admin</c> con todos los permisos de G1),
        /// devolviendo 403 <c>FORBIDDEN</c> en POST y 405 en GET sin filtrar ningún contacto (T086).
        /// </summary>
        [Fact]
        public async Task IntegrationContactsLookupRemainsForbiddenForHumanClubAdminWithoutLeakingContacts()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_contact_lookup_admin_denied",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            using var postRequest = CreateAuthenticatedRequest(
                HttpMethod.Post,
                @"/api/v1/identity/contacts/lookup",
                userId: @"usr_admin_club",
                sessionId: @"ses_contact_lookup_admin_denied",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[]
                {
                    Constants.Permissions.IdentityAdmin,
                    Constants.Permissions.UserSummaryRead,
                    Constants.Permissions.UserLookup,
                    Constants.Permissions.ContactsRead,
                });
            postRequest.Content = JsonContent.Create(new
            {
                purpose = @"club-notification",
                userIds = new[] { @"usr_player_minor", @"usr_member_active" },
            });

            using var postResponse = await host.Client.SendAsync(postRequest, cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, postResponse.StatusCode);

            var postBody = await postResponse.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", postBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000201", postBody, StringComparison.Ordinal);
            using var postProblem = JsonDocument.Parse(postBody);
            Assert.Equal(Constants.ErrorCodes.IntegrationForbidden, postProblem.RootElement.GetProperty(@"code").GetString());

            using var getRequest = CreateAuthenticatedRequest(
                HttpMethod.Get,
                @"/api/v1/identity/contacts/lookup",
                userId: @"usr_admin_club",
                sessionId: @"ses_contact_lookup_admin_denied",
                roles: new[] { Constants.Roles.ClubAdmin });

            using var getResponse = await host.Client.SendAsync(getRequest, cancellationToken);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, getResponse.StatusCode);

            var getBody = await getResponse.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"@mock.g1.com", getBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000201", getBody, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/users/{userId}/summary</c> nunca expone correo,
        /// teléfono ni datos de tutor para ningún usuario, incluidos menores como <c>player.minor</c>
        /// y personas con teléfono persistido en base de datos.
        /// </summary>
        /// <param name="targetUserId">Identificador del usuario consultado.</param>
        /// <param name="expectedDisplayName">Nombre visible esperado.</param>
        /// <param name="expectedRole">Rol activo esperado.</param>
        /// <param name="expectedActive">Estado activo esperado.</param>
        [Theory]
        [InlineData(@"usr_player_minor", @"Jugador Menor", Constants.Roles.Player, true)]
        [InlineData(@"usr_member_unverified_phone", @"Socio Teléfono Pendiente", Constants.Roles.Member, true)]
        [InlineData(@"usr_tutor_familiar", @"Tutor Familiar", Constants.Roles.Tutor, true)]
        [InlineData(@"usr_coach_ana", @"Ana Entrenadora", Constants.Roles.Coach, true)]
        [InlineData(@"usr_inactive", @"Usuario Inactivo", Constants.Roles.Member, false)]
        public async Task GetUserSummaryNeverExposesEmailPhoneOrTutorDataIncludingMinors(
            string targetUserId,
            string expectedDisplayName,
            string expectedRole,
            bool expectedActive)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SetPersonaPhoneAsync(host.Services, @"usr_player_minor", SyntheticMinorPhone, cancellationToken);
            var targetPersona = await GetPersonaAsync(host.Services, targetUserId, cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_summary_isolation",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                $@"/api/v1/identity/users/{targetUserId}/summary",
                userId: @"usr_admin_club",
                sessionId: @"ses_summary_isolation",
                roles: new[] { Constants.Roles.ClubAdmin },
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
            Assert.DoesNotContain(targetPersona.Email, rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000001", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(SyntheticMinorPhone, rawBody, StringComparison.Ordinal);
            if (!String.IsNullOrWhiteSpace(targetPersona.Phone))
            {
                Assert.DoesNotContain(targetPersona.Phone, rawBody, StringComparison.Ordinal);
            }

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            AssertMinimizedUserSummary(root, targetUserId, expectedDisplayName, new[] { expectedRole }, expectedActive);
        }

        /// <summary>
        /// Verifica que <c>POST /api/v1/identity/users/lookup</c> nunca expone correo, teléfono ni datos de tutor
        /// para ninguna de las 15 personas sembradas, incluyendo <c>player.minor</c> y personas con teléfono persistido.
        /// </summary>
        [Fact]
        public async Task PostUserLookupNeverExposesEmailPhoneOrTutorDataAcrossAllSeededPersonas()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SetPersonaPhoneAsync(host.Services, @"usr_player_minor", SyntheticMinorPhone, cancellationToken);
            var seededPersonas = await GetAllPersonasAsync(host.Services, cancellationToken);
            Assert.Equal(15, seededPersonas.Count);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_lookup_isolation",
                userId: @"usr_admin_club",
                cancellationToken: cancellationToken);

            var requestedUserIds = seededPersonas
                .Select(persona => persona.UserId)
                .ToArray();

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Post,
                UserLookupPath,
                userId: @"usr_admin_club",
                sessionId: @"ses_lookup_isolation",
                roles: new[] { Constants.Roles.ClubAdmin },
                permissions: new[] { Constants.Permissions.UserLookup });
            request.Content = JsonContent.Create(new { userIds = requestedUserIds });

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
            Assert.DoesNotContain(SyntheticMinorPhone, rawBody, StringComparison.Ordinal);

            foreach (var persona in seededPersonas)
            {
                Assert.DoesNotContain(persona.Email, rawBody, StringComparison.OrdinalIgnoreCase);
                if (!String.IsNullOrWhiteSpace(persona.Phone))
                {
                    Assert.DoesNotContain(persona.Phone, rawBody, StringComparison.Ordinal);
                }
            }

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            var users = root.GetProperty(@"users").EnumerateArray().ToList();
            var missing = root.GetProperty(@"missing").EnumerateArray().ToList();

            Assert.Equal(15, users.Count);
            Assert.Empty(missing);

            var personasById = seededPersonas.ToDictionary(persona => persona.UserId, StringComparer.Ordinal);
            var minorFound = false;

            foreach (var userElement in users)
            {
                var propertyNames = userElement.EnumerateObject()
                    .Select(property => property.Name)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();

                Assert.Equal(new[] { @"active", @"displayName", @"roles", @"userId" }, propertyNames);

                foreach (var forbiddenProperty in ForbiddenThirdPartySummaryProperties)
                {
                    Assert.False(
                        userElement.TryGetProperty(forbiddenProperty, out _),
                        $@"El resumen de lookup no debe contener la propiedad '{forbiddenProperty}'.");
                }

                var resolvedUserId = userElement.GetProperty(@"userId").GetString() ?? String.Empty;
                Assert.True(personasById.TryGetValue(resolvedUserId, out var expectedPersona));
                Assert.Equal(expectedPersona.DisplayName, userElement.GetProperty(@"displayName").GetString());
                Assert.Equal(expectedPersona.CanAuthorize(), userElement.GetProperty(@"active").GetBoolean());

                if (String.Equals(resolvedUserId, @"usr_player_minor", StringComparison.Ordinal))
                {
                    minorFound = true;
                    Assert.Equal(new[] { Constants.Roles.Player }, ReadStringArray(userElement, @"roles"));
                }
            }

            Assert.True(minorFound, @"La respuesta de lookup debe incluir el resumen minimizado de player.minor.");
        }

        /// <summary>
        /// Verifica la restricción de autoservicio en <c>GET /api/v1/identity/me</c> (equivalente mientras
        /// <c>/connect/userinfo</c> no está implementado en esta rama): devuelve únicamente los datos propios
        /// de la persona autenticada e ignora cualquier identificador ajeno enviado en query o cabeceras.
        /// </summary>
        /// <param name="queryString">Cadena de consulta con identificadores ajenos que deben ignorarse.</param>
        /// <param name="foreignHeaderName">Nombre de la cabecera con identificador ajeno.</param>
        /// <param name="foreignHeaderValue">Valor de la cabecera con identificador ajeno.</param>
        [Theory]
        [InlineData(@"?userId=usr_player_minor", @"X-User-Id", @"usr_player_minor")]
        [InlineData(@"?sub=usr_member_unverified_phone", @"X-Target-UserId", @"usr_member_unverified_phone")]
        [InlineData(@"?user_id=usr_admin_club&email=admin@mock.g1.com", @"X-On-Behalf-Of", @"usr_admin_club")]
        [InlineData(@"?userId=usr_tutor_familiar&includeContact=true", @"X-Impersonate-User", @"usr_tutor_familiar")]
        public async Task GetMeReturnsOnlyAuthenticatedUserDataAndIgnoresForeignUserIdInQueryAndHeaders(
            string queryString,
            string foreignHeaderName,
            string foreignHeaderValue)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SetPersonaPhoneAsync(host.Services, @"usr_player_minor", SyntheticMinorPhone, cancellationToken);
            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_me_isolation_coach",
                userId: @"usr_coach_ana",
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                $@"{MePath}{queryString}",
                userId: @"usr_coach_ana",
                sessionId: @"ses_me_isolation_coach",
                roles: new[] { Constants.Roles.Coach });
            request.Headers.TryAddWithoutValidation(foreignHeaderName, foreignHeaderValue);

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"usr_player_minor", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(@"minor@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"usr_member_unverified_phone", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(@"unverified.phone@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"usr_admin_club", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(@"admin@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"usr_tutor_familiar", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(@"tutor@mock.g1.com", rawBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"600000001", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(SyntheticMinorPhone, rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;

            Assert.Equal(@"usr_coach_ana", root.GetProperty(@"userId").GetString());
            Assert.Equal(@"Ana Entrenadora", root.GetProperty(@"displayName").GetString());
            Assert.Equal(@"ana.coach@mock.g1.com", root.GetProperty(@"email").GetString());
            Assert.True(root.GetProperty(@"emailVerified").GetBoolean());
            Assert.Equal(@"ses_me_isolation_coach", root.GetProperty(@"sessionId").GetString());
            Assert.Equal(new[] { Constants.Roles.Coach }, ReadStringArray(root, @"roles"));
            Assert.Empty(ReadStringArray(root, @"permissions"));

            foreach (var forbiddenProperty in ForbiddenSelfServiceContactProperties)
            {
                Assert.False(
                    root.TryGetProperty(forbiddenProperty, out _),
                    $@"La respuesta de /me no debe exponer la propiedad '{forbiddenProperty}'.");
            }
        }

        /// <summary>
        /// Verifica que <c>GET /api/v1/identity/me</c> nunca expone el número de teléfono propio en v1
        /// (incluso cuando la persona autenticada tiene teléfono persistido como <c>member.phone-unverified</c>).
        /// </summary>
        [Fact]
        public async Task GetMeDoesNotExposeOwnPhoneNumberInVersion1()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await CreateHostAsync(cancellationToken);

            await SeedActiveSessionAsync(
                host.Services,
                sessionId: @"ses_me_phone_isolation",
                userId: @"usr_member_unverified_phone",
                cancellationToken: cancellationToken);

            using var request = CreateAuthenticatedRequest(
                HttpMethod.Get,
                $@"{MePath}?userId=usr_player_minor",
                userId: @"usr_member_unverified_phone",
                sessionId: @"ses_me_phone_isolation",
                roles: new[] { Constants.Roles.Member });

            using var response = await host.Client.SendAsync(request, cancellationToken);

            await ContractResponseAssertions.MatchesAsync(
                response,
                MePath,
                @"get",
                HttpStatusCode.OK,
                cancellationToken);

            AssertNoStoreHeader(response);

            var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain(@"600000001", rawBody, StringComparison.Ordinal);
            Assert.DoesNotContain(@"usr_player_minor", rawBody, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;

            Assert.Equal(@"usr_member_unverified_phone", root.GetProperty(@"userId").GetString());
            Assert.Equal(@"unverified.phone@mock.g1.com", root.GetProperty(@"email").GetString());
            Assert.False(root.GetProperty(@"phoneVerified").GetBoolean());
            Assert.False(root.TryGetProperty(@"phone", out _));
            Assert.False(root.TryGetProperty(@"phoneNumber", out _));
        }

        private static YamlMappingNode LoadContract()
        {
            var path = Path.Combine(AppContext.BaseDirectory, @"openapi.v1.yaml");
            using var reader = new StreamReader(path);
            var stream = new YamlStream();
            stream.Load(reader);

            return (YamlMappingNode)stream.Documents.Single().RootNode;
        }

        private static YamlNode Node(YamlNode node, params string[] keys)
        {
            var current = node;
            foreach (var key in keys)
            {
                current = Map(current)[key];
            }

            return current;
        }

        private static IReadOnlyDictionary<string, YamlNode> Map(YamlNode node, params string[] keys)
        {
            var target = (YamlMappingNode)Node(node, keys);
            return target.Children.ToDictionary(
                entry => Scalar(entry.Key),
                entry => entry.Value,
                StringComparer.Ordinal);
        }

        private static IReadOnlyList<YamlNode> Sequence(YamlNode node)
        {
            return ((YamlSequenceNode)node).Children.ToArray();
        }

        private static string Scalar(IReadOnlyDictionary<string, YamlNode> map, string key)
        {
            return Scalar(map[key]);
        }

        private static string Scalar(YamlNode node, params string[] keys)
        {
            return ((YamlScalarNode)Node(node, keys)).Value
                ?? throw new InvalidOperationException(@"El contrato OpenAPI contiene un valor escalar vacío.");
        }

        private static void AssertNoStoreHeader(HttpResponseMessage response)
        {
            Assert.True(response.Headers.TryGetValues(Constants.Headers.CacheControl, out var values));
            Assert.Equal(Constants.Headers.NoStore, Assert.Single(values));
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

            foreach (var forbiddenProperty in ForbiddenThirdPartySummaryProperties)
            {
                Assert.False(
                    element.TryGetProperty(forbiddenProperty, out _),
                    $@"El resumen del usuario no debe exponer la propiedad '{forbiddenProperty}'.");
            }
        }

        private static string[] ReadStringArray(JsonElement element, string propertyName)
        {
            return element.GetProperty(propertyName)
                .EnumerateArray()
                .Select(item => item.GetString() ?? String.Empty)
                .ToArray();
        }

        private static async Task SetPersonaPhoneAsync(
            IServiceProvider services,
            string userId,
            string phone,
            CancellationToken cancellationToken)
        {
            using var scope = services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            var persona = await dbContext.MockPersonas.SingleAsync(
                candidate => candidate.UserId == userId,
                cancellationToken);
            persona.Phone = phone;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        private static async Task<MockPersona> GetPersonaAsync(
            IServiceProvider services,
            string userId,
            CancellationToken cancellationToken)
        {
            using var scope = services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            return await dbContext.MockPersonas
                .AsNoTracking()
                .SingleAsync(candidate => candidate.UserId == userId, cancellationToken);
        }

        private static async Task<IReadOnlyList<MockPersona>> GetAllPersonasAsync(
            IServiceProvider services,
            CancellationToken cancellationToken)
        {
            using var scope = services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
            return await dbContext.MockPersonas
                .AsNoTracking()
                .OrderBy(persona => persona.UserId)
                .ToListAsync(cancellationToken);
        }

        private static async Task SeedActiveSessionAsync(
            IServiceProvider services,
            string sessionId,
            string userId,
            CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            using var scope = services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();

            var session = new Session
            {
                SessionId = sessionId,
                UserId = userId,
                ClientId = @"cli_mock_spa",
                CreatedAt = now.AddMinutes(-5),
                LastSeenAt = now.AddMinutes(-5),
                ExpiresAt = now.AddMinutes(25),
                AbsoluteExpiresAt = now.AddHours(11),
                Status = SessionStatus.Active,
                AuthenticationMethods = new List<string> { @"pwd", @"mock_persona" },
                DeviceLabel = @"Navegador de pruebas",
            };

            dbContext.Sessions.Add(session);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        private static HttpRequestMessage CreateAuthenticatedRequest(
            HttpMethod method,
            string path,
            string userId,
            string sessionId,
            IEnumerable<string>? roles = null,
            IEnumerable<string>? permissions = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.TryAddWithoutValidation(TestUserIdHeader, userId);
            request.Headers.TryAddWithoutValidation(TestSessionIdHeader, sessionId);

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

        private static async Task<TestHost> CreateHostAsync(CancellationToken cancellationToken)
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
            builder.Services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthScheme;
                    options.DefaultChallengeScheme = TestAuthScheme;
                    options.DefaultForbidScheme = TestAuthScheme;
                })
                .AddScheme<AuthenticationSchemeOptions, TestIdentityAuthenticationHandler>(
                    TestAuthScheme,
                    _ => { });
            builder.Services.AddIdentityPersistence($@"ContactIsolationTests_{Guid.NewGuid():N}");
            builder.WebHost.UseUrls(@"http://127.0.0.1:0");

            var app = builder.Build();

            using (var scope = app.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<G1IdentityDbContext>();
                await dbContext.Database.EnsureCreatedAsync(cancellationToken);
                await SeedData.EnsureSeedDataAsync(dbContext, cancellationToken);
            }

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
            /// <summary>
            /// Inicializa el manejador de autenticación sintética para las pruebas de aislamiento.
            /// </summary>
            /// <param name="options">Opciones monitorizadas del esquema.</param>
            /// <param name="logger">Factoría de registros.</param>
            /// <param name="encoder">Codificador de URLs.</param>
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

        private sealed class TestHost : IAsyncDisposable
        {
            private readonly WebApplication _app;
            private readonly CancellationToken _cancellationToken;

            /// <summary>
            /// Inicializa una instancia del host aislado de pruebas.
            /// </summary>
            /// <param name="app">Aplicación ASP.NET Core iniciada en puerto dinámico.</param>
            /// <param name="client">Cliente HTTP conectado al host aislado.</param>
            /// <param name="cancellationToken">Token de cancelación de la prueba.</param>
            internal TestHost(WebApplication app, HttpClient client, CancellationToken cancellationToken)
            {
                _app = app;
                _cancellationToken = cancellationToken;
                Client = client;
            }

            /// <summary>
            /// Cliente HTTP configurado contra la URL dinámica del host.
            /// </summary>
            internal HttpClient Client { get; }

            /// <summary>
            /// Proveedor de servicios del host de pruebas.
            /// </summary>
            internal IServiceProvider Services => _app.Services;

            /// <summary>
            /// Libera el cliente HTTP y detiene el host de pruebas.
            /// </summary>
            /// <returns>Una tarea que representa la liberación asíncrona.</returns>
            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _app.StopAsync(_cancellationToken);
                await _app.DisposeAsync();
            }
        }
    }
}
