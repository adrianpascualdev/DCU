using System.Security.Claims;
using System.Text.Json;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Exceptions;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace G1.Identity.Mock.Endpoints
{
    /// <summary>
    /// Publica los endpoints de identidad del usuario autenticado, consulta mínima de resúmenes
    /// de terceros y contratos intergrupales v2.0.0 (T036, T037 y T086).
    /// </summary>
    public static class IdentityEndpoints
    {
        private const string MePath = @"/api/v1/identity/me";
        private const string UserSummaryPath = @"/api/v1/identity/users/{userId}/summary";
        private const string UserLookupPath = @"/api/v1/identity/users/lookup";
        private const string UserVerificationPath = @"/api/v1/identity/users/{userId}/verification";
        private const string MeDelegationPath = @"/api/v1/identity/me/delegations/{subjectUserId}";
        private const string ContactsLookupPath = @"/api/v1/identity/contacts/lookup";
        private const string GetCurrentIdentityOperationName = @"getCurrentIdentity";
        private const string GetUserSummaryOperationName = @"getUserSummary";
        private const string LookupUsersOperationName = @"lookupUsers";
        private const string VerifyUserOperationName = @"verifyUser";
        private const string GetDelegationOperationName = @"getDelegation";
        private const string LookupContactsOperationName = @"lookupContacts";
        private const string IdentityTag = @"Identity";
        private const string IntegrationTag = @"Integration";
        private const string IdentityAudience = @"identity-api";
        private const string IdentityScope = @"identity.api";
        private const string G3ServiceClient = @"g3-service";
        private const string G4ServiceClient = @"g4-service";
        private const string ClubNotificationPurpose = @"club-notification";
        private const string EmailChannelType = @"email";
        private const string PhoneChannelType = @"phone";
        private const string ActiveDelegationStatus = @"active";
        private const string DeportivaModule = @"deportiva";
        private const string SociosModule = @"socios";
        private const string UserIdPrefix = @"usr_";
        private const string SessionIdPrefix = @"ses_";
        private const string AuditEventIdPrefix = @"evt_";
        private const string UnknownActorId = @"unknown";
        private const string InvalidTargetId = @"invalid";
        private const string BearerInvalidTokenChallenge = @"Bearer error=""invalid_token""";
        private const string InvalidRequestErrorCode = @"INVALID_REQUEST";
        private const string UserNotFoundErrorCode = @"USER_NOT_FOUND";
        private const string DelegationNotFoundErrorCode = @"DELEGATION_NOT_FOUND";
        private const string InvalidRequestErrorType = @"https://identity.example.test/errors/invalid-request";
        private const string DelegationNotFoundErrorType = @"https://identity.example.test/errors/delegation-not-found";
        private const int MinimumLookupBatchSize = 1;
        private const int MaximumLookupBatchSize = 100;
        private const int MaximumIdentifierLength = 128;

        /// <summary>
        /// Registra las rutas de identidad y los contratos intergrupales de <c>openapi.v2.yaml</c>
        /// en el enrutador de la aplicación.
        /// </summary>
        /// <param name="endpoints">Constructor de rutas de la aplicación.</param>
        /// <returns>El mismo constructor de rutas para encadenamiento fluido.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="endpoints"/> es nulo.
        /// </exception>
        public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
        {
            ArgumentNullException.ThrowIfNull(endpoints);

            // T036: identidad y permisos efectivos del usuario autenticado.
            endpoints.MapGet(MePath, GetCurrentIdentityAsync)
                .RequireAuthorization(Constants.Policies.MeUser)
                .WithName(GetCurrentIdentityOperationName)
                .WithTags(IdentityTag)
                .WithSummary(@"Identidad y permisos efectivos")
                .WithDescription(
                    @"Devuelve la identidad del usuario autenticado, sus roles y permisos efectivos. Acepta cookie o Bearer y produce la misma respuesta. No incluye datos de otros usuarios ni contacto de terceros.")
                .Produces<MeResponse>(StatusCodes.Status200OK, Constants.ContentTypes.Json)
                .ProducesProblem(StatusCodes.Status401Unauthorized, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status429TooManyRequests, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status500InternalServerError, Constants.ContentTypes.ProblemJson);

            // T037: resumen mínimo de otro usuario sin correo, teléfono ni datos de tutor (D-017).
            endpoints.MapGet(UserSummaryPath, GetUserSummaryAsync)
                .RequireAuthorization(Constants.Permissions.UserSummaryRead)
                .RequireRateLimiting(Constants.Policies.Summary)
                .WithName(GetUserSummaryOperationName)
                .WithTags(IdentityTag)
                .WithSummary(@"Resumen mínimo de otro usuario")
                .WithDescription(
                    @"Devuelve solo userId, displayName, roles y active. Excluye correo, teléfono, datos del tutor y cualquier dato sensible. Un usuario inexistente o no visible devuelve 404 para no permitir enumeración.")
                .Produces<UserSummaryResponse>(StatusCodes.Status200OK, Constants.ContentTypes.Json)
                .ProducesProblem(StatusCodes.Status401Unauthorized, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status403Forbidden, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status404NotFound, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status429TooManyRequests, Constants.ContentTypes.ProblemJson);

            // T037: resolución por lote de 1 a 100 identificadores deduplicados en orden determinista.
            endpoints.MapPost(UserLookupPath, LookupUsersAsync)
                .RequireAuthorization(Constants.Permissions.UserLookup)
                .RequireRateLimiting(Constants.Policies.Summary)
                .WithName(LookupUsersOperationName)
                .WithTags(IdentityTag)
                .WithSummary(@"Resumen por lote")
                .WithDescription(
                    @"Resuelve hasta 100 identificadores por petición, deduplica y separa users y missing.")
                .Produces<UserLookupResponse>(StatusCodes.Status200OK, Constants.ContentTypes.Json)
                .ProducesProblem(StatusCodes.Status400BadRequest, Constants.ContentTypes.ProblemJson)
                .ProducesValidationProblem(StatusCodes.Status400BadRequest, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status401Unauthorized, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status403Forbidden, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status429TooManyRequests, Constants.ContentTypes.ProblemJson);

            // T086 (FR-066): verificación intergrupal de existencia y estado para G3.
            endpoints.MapGet(UserVerificationPath, VerifyUserAsync)
                .RequireAuthorization(Constants.Permissions.UserVerify)
                .RequireRateLimiting(Constants.Policies.Summary)
                .WithName(VerifyUserOperationName)
                .WithTags(IntegrationTag)
                .WithSummary(@"Verificar una identidad (G3)")
                .WithDescription(
                    @"Indica si la identidad existe y está activa, sin perfil ni contacto. Requiere un token de servicio con audiencia identity-api, scope identity.api y permiso identity.users.verify.")
                .Produces<IdentityVerificationResponse>(StatusCodes.Status200OK, Constants.ContentTypes.Json)
                .ProducesProblem(StatusCodes.Status400BadRequest, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status401Unauthorized, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status403Forbidden, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status404NotFound, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status429TooManyRequests, Constants.ContentTypes.ProblemJson);

            // T086 (FR-067): delegación activa del tutor autenticado para G2 y G3.
            endpoints.MapGet(MeDelegationPath, GetDelegationAsync)
                .RequireAuthorization()
                .RequireRateLimiting(Constants.Policies.Summary)
                .WithName(GetDelegationOperationName)
                .WithTags(IntegrationTag)
                .WithSummary(@"Delegación del tutor autenticado (G2, G3)")
                .WithDescription(
                    @"Devuelve la delegación activa del tutor autenticado sobre subjectUserId obteniendo el actor exclusivamente desde sub.")
                .Produces<DelegationResponse>(StatusCodes.Status200OK, Constants.ContentTypes.Json)
                .ProducesProblem(StatusCodes.Status400BadRequest, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status401Unauthorized, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status403Forbidden, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status404NotFound, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status429TooManyRequests, Constants.ContentTypes.ProblemJson);

            // T086 (FR-068 y FR-071): contactos verificados y consentidos para G4.
            endpoints.MapPost(ContactsLookupPath, LookupContactsAsync)
                .RequireAuthorization(Constants.Permissions.ContactsRead)
                .RequireRateLimiting(Constants.Policies.Summary)
                .WithName(LookupContactsOperationName)
                .WithTags(IntegrationTag)
                .WithSummary(@"Contactos verificados y consentidos (G4)")
                .WithDescription(
                    @"Requiere token de servicio con audiencia identity-api, scope identity.api y permiso identity.contacts.read. Devuelve solo canales verificados y consentidos para club-notification.")
                .Produces<ContactsLookupResponse>(StatusCodes.Status200OK, Constants.ContentTypes.Json)
                .ProducesProblem(StatusCodes.Status400BadRequest, Constants.ContentTypes.ProblemJson)
                .ProducesValidationProblem(StatusCodes.Status400BadRequest, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status401Unauthorized, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status403Forbidden, Constants.ContentTypes.ProblemJson)
                .ProducesProblem(StatusCodes.Status429TooManyRequests, Constants.ContentTypes.ProblemJson);

            return endpoints;
        }

        private static async Task<IResult> GetCurrentIdentityAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            ApplyIdentityResponseHeaders(httpContext);

            var caller = await ValidateActiveCallerSessionAsync(httpContext, dbContext, cancellationToken);
            if (caller is null)
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.SessionInvalid, cancellationToken);
            }

            var persona = caller.Persona;
            var activeSession = caller.Session;

            var roles = await GetActiveRolesAsync(dbContext, persona.UserId, cancellationToken);
            var effectivePermissions = await GetEffectivePermissionsAsync(httpContext, dbContext, persona, cancellationToken);
            var authenticationMethods = activeSession.AuthenticationMethods.Count > 0
                ? activeSession.AuthenticationMethods
                : persona.AuthenticationMethods.ToArray();

            var response = new MeResponse
            {
                UserId = persona.UserId,
                DisplayName = persona.DisplayName,
                Email = persona.Email,
                EmailVerified = persona.EmailVerified,
                PhoneVerified = persona.PhoneVerified,
                Roles = roles,
                Permissions = effectivePermissions,
                SessionId = activeSession.SessionId,
                AuthenticatedAt = activeSession.AuthenticatedAt,
                ExpiresAt = activeSession.ExpiresAt,
                AuthenticationMethods = authenticationMethods,
            };

            return TypedResults.Ok(response);
        }

        private static async Task<IResult> GetUserSummaryAsync(
            HttpContext httpContext,
            string userId,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            ApplyIdentityResponseHeaders(httpContext);

            var caller = await ValidateActiveCallerSessionAsync(httpContext, dbContext, cancellationToken);
            if (caller is null)
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.SessionInvalid, cancellationToken);
            }

            if (!IsValidUserId(userId))
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.UserNotFound, cancellationToken);
            }

            var persona = await dbContext.MockPersonas
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

            if (persona is null)
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.UserNotFound, cancellationToken);
            }

            var roles = await GetActiveRolesAsync(dbContext, persona.UserId, cancellationToken);

            var response = new UserSummaryResponse
            {
                UserId = persona.UserId,
                DisplayName = persona.DisplayName,
                Roles = roles,
                Active = persona.CanAuthorize(),
            };

            return TypedResults.Ok(response);
        }

        private static async Task<IResult> LookupUsersAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            ApplyIdentityResponseHeaders(httpContext);

            var caller = await ValidateActiveCallerSessionAsync(httpContext, dbContext, cancellationToken);
            if (caller is null)
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.SessionInvalid, cancellationToken);
            }

            UserLookupRequest? request;
            try
            {
                if (!httpContext.Request.HasJsonContentType())
                {
                    return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.RequestInvalid, cancellationToken);
                }

                request = await httpContext.Request.ReadFromJsonAsync<UserLookupRequest>(cancellationToken);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.RequestInvalid, cancellationToken);
            }

            if (request?.UserIds is null
                || request.UserIds.Count < MinimumLookupBatchSize
                || request.UserIds.Count > MaximumLookupBatchSize)
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.RequestInvalid, cancellationToken);
            }

            var uniqueUserIds = new List<string>(request.UserIds.Count);
            var seenUserIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidateId in request.UserIds)
            {
                if (!IsValidUserId(candidateId))
                {
                    return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.RequestInvalid, cancellationToken);
                }

                if (seenUserIds.Add(candidateId))
                {
                    uniqueUserIds.Add(candidateId);
                }
            }

            var foundPersonas = await dbContext.MockPersonas
                .AsNoTracking()
                .Where(persona => uniqueUserIds.Contains(persona.UserId))
                .ToListAsync(cancellationToken);

            var personasById = foundPersonas.ToDictionary(
                persona => persona.UserId,
                StringComparer.Ordinal);

            var foundUserIds = foundPersonas
                .Select(persona => persona.UserId)
                .ToList();

            var rolesByUser = await GetActiveRolesByUserAsync(dbContext, foundUserIds, cancellationToken);

            var resolvedUsers = new List<UserSummaryResponse>(foundPersonas.Count);
            var missingUserIds = new List<string>();

            foreach (var requestedUserId in uniqueUserIds)
            {
                if (personasById.TryGetValue(requestedUserId, out var persona))
                {
                    var roles = rolesByUser.TryGetValue(persona.UserId, out var assignedRoles)
                        ? assignedRoles
                        : Array.Empty<string>();

                    resolvedUsers.Add(new UserSummaryResponse
                    {
                        UserId = persona.UserId,
                        DisplayName = persona.DisplayName,
                        Roles = roles,
                        Active = persona.CanAuthorize(),
                    });
                }
                else
                {
                    missingUserIds.Add(requestedUserId);
                }
            }

            var response = new UserLookupResponse
            {
                Users = resolvedUsers,
                Missing = missingUserIds,
            };

            return TypedResults.Ok(response);
        }

        private static async Task<IResult> VerifyUserAsync(
            HttpContext httpContext,
            string userId,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            var correlationId = ApplyIdentityResponseHeaders(httpContext);
            var actorId = GetServiceActorId(httpContext.User);

            if (!IsValidUserId(userId))
            {
                await RecordVerificationAuditAsync(
                    httpContext,
                    dbContext,
                    actorId,
                    userId,
                    @"invalid",
                    AuditEventResult.Denied,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    InvalidRequestErrorType,
                    @"Petición inválida",
                    @"El identificador de usuario no tiene un formato válido.",
                    InvalidRequestErrorCode,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            var persona = await dbContext.MockPersonas
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

            if (persona is null)
            {
                await RecordVerificationAuditAsync(
                    httpContext,
                    dbContext,
                    actorId,
                    userId,
                    @"not_found",
                    AuditEventResult.Denied,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    Constants.ErrorTypes.UserNotFound,
                    @"Identidad no encontrada",
                    @"La identidad no existe.",
                    UserNotFoundErrorCode,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            var status = persona.GetVerificationStatus();
            await RecordVerificationAuditAsync(
                httpContext,
                dbContext,
                actorId,
                persona.UserId,
                status,
                AuditEventResult.Success,
                correlationId,
                cancellationToken);

            var response = new IdentityVerificationResponse
            {
                UserId = persona.UserId,
                Status = status,
            };

            return TypedResults.Ok(response);
        }

        private static async Task<IResult> GetDelegationAsync(
            HttpContext httpContext,
            string subjectUserId,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            var correlationId = ApplyIdentityResponseHeaders(httpContext);

            if (IsServicePrincipal(httpContext.User))
            {
                await RecordAccessDeniedAuditAsync(
                    httpContext,
                    dbContext,
                    GetServiceActorId(httpContext.User),
                    MeDelegationPath,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    Constants.ErrorTypes.IntegrationForbidden,
                    @"Permiso insuficiente",
                    @"El token no concede el permiso necesario.",
                    Constants.ErrorCodes.IntegrationForbidden,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            if (!HasValidIntegrationUserAudience(httpContext.User))
            {
                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status401Unauthorized,
                    Constants.ErrorTypes.IntegrationUnauthenticated,
                    @"No autenticado",
                    @"Falta el token o no es válido para este recurso.",
                    Constants.ErrorCodes.IntegrationUnauthenticated,
                    correlationId,
                    includeWwwAuthenticate: true,
                    cancellationToken);
            }

            if (!HasValidIntegrationUserScope(httpContext.User))
            {
                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    Constants.ErrorTypes.IntegrationForbidden,
                    @"Permiso insuficiente",
                    @"El token no concede el permiso necesario.",
                    Constants.ErrorCodes.IntegrationForbidden,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            // Reutiliza la validación de sesión activa y obtiene el actor exclusivamente desde sub.
            var caller = await ValidateActiveCallerSessionAsync(httpContext, dbContext, cancellationToken);
            if (caller is null)
            {
                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status401Unauthorized,
                    Constants.ErrorTypes.IntegrationUnauthenticated,
                    @"No autenticado",
                    @"Falta el token o no es válido para este recurso.",
                    Constants.ErrorCodes.IntegrationUnauthenticated,
                    correlationId,
                    includeWwwAuthenticate: true,
                    cancellationToken);
            }

            var guardianUserId = caller.Persona.UserId;
            if (!IsValidUserId(subjectUserId))
            {
                await RecordDelegationAuditAsync(
                    httpContext,
                    dbContext,
                    guardianUserId,
                    subjectUserId,
                    @"invalid",
                    AuditEventResult.Denied,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    InvalidRequestErrorType,
                    @"Petición inválida",
                    @"El identificador del menor no tiene un formato válido.",
                    InvalidRequestErrorCode,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            var timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            var nowUtc = timeProvider.GetUtcNow();

            var candidateDelegations = await dbContext.GuardianDelegations
                .AsNoTracking()
                .Where(delegation => delegation.GuardianUserId == guardianUserId
                    && delegation.SubjectUserId == subjectUserId
                    && delegation.RevokedAtUtc == null)
                .ToListAsync(cancellationToken);

            var activeDelegation = candidateDelegations.FirstOrDefault(delegation => delegation.IsActive(nowUtc));
            var allowedModules = activeDelegation is null
                ? Array.Empty<string>()
                : activeDelegation.Modules
                    .Where(IsSupportedDelegationModule)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(module => module, StringComparer.Ordinal)
                    .ToArray();

            if (activeDelegation is null || allowedModules.Length == 0)
            {
                await RecordDelegationAuditAsync(
                    httpContext,
                    dbContext,
                    guardianUserId,
                    subjectUserId,
                    @"not_found",
                    AuditEventResult.Denied,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    DelegationNotFoundErrorType,
                    @"Delegación no encontrada",
                    @"No hay una delegación activa sobre esa persona.",
                    DelegationNotFoundErrorCode,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            await RecordDelegationAuditAsync(
                httpContext,
                dbContext,
                guardianUserId,
                activeDelegation.SubjectUserId,
                @"active",
                AuditEventResult.Success,
                correlationId,
                cancellationToken);

            var response = new DelegationResponse
            {
                SubjectUserId = activeDelegation.SubjectUserId,
                Status = ActiveDelegationStatus,
                Modules = allowedModules,
            };

            return TypedResults.Ok(response);
        }

        private static async Task<IResult> LookupContactsAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            var correlationId = ApplyIdentityResponseHeaders(httpContext);
            var actorId = GetServiceActorId(httpContext.User);

            ContactsLookupRequest? request;
            try
            {
                if (!httpContext.Request.HasJsonContentType())
                {
                    await RecordContactsLookupAuditAsync(
                        httpContext,
                        dbContext,
                        actorId,
                        requestedCount: 0,
                        @"invalid",
                        AuditEventResult.Denied,
                        correlationId,
                        cancellationToken);

                    return await WriteIntegrationProblemAsync(
                        httpContext,
                        StatusCodes.Status400BadRequest,
                        InvalidRequestErrorType,
                        @"Petición inválida",
                        @"Indica el propósito club-notification y entre 1 y 100 identificadores en userIds.",
                        InvalidRequestErrorCode,
                        correlationId,
                        includeWwwAuthenticate: false,
                        cancellationToken);
                }

                request = await httpContext.Request.ReadFromJsonAsync<ContactsLookupRequest>(cancellationToken);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
            {
                await RecordContactsLookupAuditAsync(
                    httpContext,
                    dbContext,
                    actorId,
                    requestedCount: 0,
                    @"invalid",
                    AuditEventResult.Denied,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    InvalidRequestErrorType,
                    @"Petición inválida",
                    @"Indica el propósito club-notification y entre 1 y 100 identificadores en userIds.",
                    InvalidRequestErrorCode,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            var requestedCount = request?.UserIds?.Count ?? 0;
            if (request is null
                || !String.Equals(request.Purpose, ClubNotificationPurpose, StringComparison.Ordinal)
                || request.UserIds is null
                || request.UserIds.Count < MinimumLookupBatchSize
                || request.UserIds.Count > MaximumLookupBatchSize)
            {
                await RecordContactsLookupAuditAsync(
                    httpContext,
                    dbContext,
                    actorId,
                    requestedCount,
                    @"invalid",
                    AuditEventResult.Denied,
                    correlationId,
                    cancellationToken);

                return await WriteIntegrationProblemAsync(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    InvalidRequestErrorType,
                    @"Petición inválida",
                    @"Indica el propósito club-notification y entre 1 y 100 identificadores en userIds.",
                    InvalidRequestErrorCode,
                    correlationId,
                    includeWwwAuthenticate: false,
                    cancellationToken);
            }

            var uniqueUserIds = new List<string>(request.UserIds.Count);
            var seenUserIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidateId in request.UserIds)
            {
                if (!IsValidUserId(candidateId))
                {
                    await RecordContactsLookupAuditAsync(
                        httpContext,
                        dbContext,
                        actorId,
                        requestedCount,
                        @"invalid",
                        AuditEventResult.Denied,
                        correlationId,
                        cancellationToken);

                    return await WriteIntegrationProblemAsync(
                        httpContext,
                        StatusCodes.Status400BadRequest,
                        InvalidRequestErrorType,
                        @"Petición inválida",
                        @"Todos los elementos de userIds deben ser identificadores opacos con prefijo usr_.",
                        InvalidRequestErrorCode,
                        correlationId,
                        includeWwwAuthenticate: false,
                        cancellationToken);
                }

                if (seenUserIds.Add(candidateId))
                {
                    uniqueUserIds.Add(candidateId);
                }
            }

            // Solo las personas activas con canales verificados y consentidos vigentes aparecen en items.
            var activeUserIds = await dbContext.MockPersonas
                .AsNoTracking()
                .Where(persona => uniqueUserIds.Contains(persona.UserId) && persona.Status == PersonaStatus.Active)
                .Select(persona => persona.UserId)
                .ToListAsync(cancellationToken);

            var authorizedChannelsByUser = new Dictionary<string, ContactChannelResponse[]>(StringComparer.Ordinal);
            if (activeUserIds.Count > 0)
            {
                var candidateChannels = await dbContext.ContactChannelConsents
                    .AsNoTracking()
                    .Where(channel => activeUserIds.Contains(channel.UserId)
                        && channel.Verified
                        && channel.Purpose == ClubNotificationPurpose
                        && channel.ConsentedAtUtc != null
                        && channel.RevokedAtUtc == null)
                    .ToListAsync(cancellationToken);

                authorizedChannelsByUser = candidateChannels
                    .Where(channel => channel.IsAuthorizedForPurpose(ClubNotificationPurpose)
                        && IsSupportedContactChannelType(channel.Type)
                        && !String.IsNullOrWhiteSpace(channel.Address)
                        && channel.ConsentedAtUtc.HasValue)
                    .GroupBy(channel => channel.UserId, StringComparer.Ordinal)
                    .ToDictionary(
                        group => group.Key,
                        group => group
                            .OrderBy(channel => channel.Type, StringComparer.Ordinal)
                            .ThenBy(channel => channel.Address, StringComparer.Ordinal)
                            .Select(channel => new ContactChannelResponse
                            {
                                Type = channel.Type,
                                Address = channel.Address,
                                Verified = true,
                                ConsentedAt = channel.ConsentedAtUtc!.Value.ToUniversalTime(),
                            })
                            .ToArray(),
                        StringComparer.Ordinal);
            }

            var items = new List<ContactEntryResponse>(authorizedChannelsByUser.Count);
            foreach (var requestedUserId in uniqueUserIds)
            {
                if (authorizedChannelsByUser.TryGetValue(requestedUserId, out var channels) && channels.Length > 0)
                {
                    items.Add(new ContactEntryResponse
                    {
                        UserId = requestedUserId,
                        Channels = channels,
                    });
                }
            }

            await RecordContactsLookupAuditAsync(
                httpContext,
                dbContext,
                actorId,
                uniqueUserIds.Count,
                @"success",
                AuditEventResult.Success,
                correlationId,
                cancellationToken);

            var response = new ContactsLookupResponse
            {
                Items = items,
            };

            return TypedResults.Ok(response);
        }

        private static string ApplyIdentityResponseHeaders(HttpContext httpContext)
        {
            httpContext.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;

            var existingCorrelationId = httpContext.Response.Headers[Constants.Headers.CorrelationId].ToString();
            if (!String.IsNullOrWhiteSpace(existingCorrelationId))
            {
                return existingCorrelationId;
            }

            var traceId = ProblemResponseWriter.GetTraceId(httpContext);
            var correlationId = String.IsNullOrWhiteSpace(traceId)
                ? Guid.NewGuid().ToString(@"N")
                : traceId;
            httpContext.Response.Headers[Constants.Headers.CorrelationId] = correlationId;
            return correlationId;
        }

        private static string GetClaimedUserId(ClaimsPrincipal principal)
        {
            return principal.FindFirst(Constants.Claims.Subject)?.Value
                ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? String.Empty;
        }

        private static string GetClaimedSessionId(ClaimsPrincipal principal)
        {
            return principal.FindFirst(Constants.Claims.SessionId)?.Value ?? String.Empty;
        }

        private static async Task<AuthenticatedCaller?> ValidateActiveCallerSessionAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            var userId = GetClaimedUserId(httpContext.User);
            var sessionId = GetClaimedSessionId(httpContext.User);
            if (String.IsNullOrWhiteSpace(userId)
                || String.IsNullOrWhiteSpace(sessionId)
                || !sessionId.StartsWith(SessionIdPrefix, StringComparison.Ordinal))
            {
                return null;
            }

            var persona = await dbContext.MockPersonas
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

            if (persona is null || !persona.CanAuthorize())
            {
                return null;
            }

            var timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            var now = timeProvider.GetUtcNow();

            var activeSession = await ResolveActiveSessionAsync(
                httpContext,
                dbContext,
                persona.UserId,
                sessionId,
                now,
                cancellationToken);

            if (activeSession is null)
            {
                return null;
            }

            return new AuthenticatedCaller(persona, activeSession);
        }

        private static async Task<ResolvedSession?> ResolveActiveSessionAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            string userId,
            string sessionId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            var dbSession = await dbContext.Sessions
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.SessionId == sessionId, cancellationToken);

            if (dbSession is not null)
            {
                if (!String.Equals(dbSession.UserId, userId, StringComparison.Ordinal)
                    || dbSession.Status != SessionStatus.Active
                    || now >= dbSession.ExpiresAt
                    || now >= dbSession.AbsoluteExpiresAt)
                {
                    return null;
                }

                var effectiveExpiresAt = dbSession.ExpiresAt <= dbSession.AbsoluteExpiresAt
                    ? dbSession.ExpiresAt
                    : dbSession.AbsoluteExpiresAt;

                return new ResolvedSession(
                    dbSession.SessionId,
                    dbSession.CreatedAt,
                    effectiveExpiresAt,
                    dbSession.AuthenticationMethods.ToArray());
            }

            var sessionService = httpContext.RequestServices.GetService<ISessionService>();
            if (sessionService is null)
            {
                return null;
            }

            var matchingSession = sessionService.ListActive(userId)
                .FirstOrDefault(candidate => String.Equals(candidate.SessionId, sessionId, StringComparison.Ordinal));

            if (matchingSession is null || !sessionService.Touch(sessionId))
            {
                return null;
            }

            var updatedSession = sessionService.ListActive(userId)
                .FirstOrDefault(candidate => String.Equals(candidate.SessionId, sessionId, StringComparison.Ordinal))
                ?? matchingSession;

            var effectiveServiceExpiry = updatedSession.ExpiresAt <= updatedSession.AbsoluteExpiresAt
                ? updatedSession.ExpiresAt
                : updatedSession.AbsoluteExpiresAt;

            return new ResolvedSession(
                updatedSession.SessionId,
                updatedSession.CreatedAt,
                effectiveServiceExpiry,
                updatedSession.AuthenticationMethods);
        }

        private static async Task<string[]> GetActiveRolesAsync(
            G1IdentityDbContext dbContext,
            string userId,
            CancellationToken cancellationToken)
        {
            return await dbContext.RoleAssignments
                .AsNoTracking()
                .Where(assignment => assignment.UserId == userId && assignment.RevokedAt == null)
                .Select(assignment => assignment.RoleCode)
                .Distinct()
                .OrderBy(roleCode => roleCode)
                .ToArrayAsync(cancellationToken);
        }

        private static async Task<Dictionary<string, string[]>> GetActiveRolesByUserAsync(
            G1IdentityDbContext dbContext,
            IReadOnlyCollection<string> userIds,
            CancellationToken cancellationToken)
        {
            if (userIds.Count == 0)
            {
                return new Dictionary<string, string[]>(StringComparer.Ordinal);
            }

            var activeAssignments = await dbContext.RoleAssignments
                .AsNoTracking()
                .Where(assignment => userIds.Contains(assignment.UserId) && assignment.RevokedAt == null)
                .ToListAsync(cancellationToken);

            return activeAssignments
                .GroupBy(assignment => assignment.UserId, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .Select(assignment => assignment.RoleCode)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(roleCode => roleCode, StringComparer.Ordinal)
                        .ToArray(),
                    StringComparer.Ordinal);
        }

        private static async Task<string[]> GetEffectivePermissionsAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            MockPersona persona,
            CancellationToken cancellationToken)
        {
            if (!persona.EmailVerified)
            {
                return Array.Empty<string>();
            }

            var permissionService = httpContext.RequestServices.GetService<IUserPermissionAssignmentService>();
            if (permissionService is not null)
            {
                var activePermissions = await permissionService.GetActivePermissionsAsync(
                    persona.UserId,
                    cancellationToken);

                return activePermissions.ToArray();
            }

            return await UserPermissionAssignmentService.QueryActivePermissionsAsync(
                dbContext,
                persona.UserId,
                cancellationToken);
        }

        private static bool IsValidUserId(string? userId)
        {
            if (String.IsNullOrWhiteSpace(userId)
                || !userId.StartsWith(UserIdPrefix, StringComparison.Ordinal)
                || userId.Length <= UserIdPrefix.Length)
            {
                return false;
            }

            for (var index = UserIdPrefix.Length; index < userId.Length; index++)
            {
                var character = userId[index];
                var isValidCharacter = Char.IsAsciiLetterOrDigit(character)
                    || character == '_'
                    || character == '-';
                if (!isValidCharacter)
                {
                    return false;
                }
            }

            return true;
        }

        private static async Task<IResult> CreateProblemResultAsync(
            HttpContext httpContext,
            string errorCode,
            CancellationToken cancellationToken)
        {
            await ErrorMapping.WriteProblemAsync(httpContext, errorCode, cancellationToken);
            return TypedResults.Empty;
        }

        private static async Task<IResult> WriteIntegrationProblemAsync(
            HttpContext httpContext,
            int statusCode,
            string errorType,
            string title,
            string detail,
            string errorCode,
            string correlationId,
            bool includeWwwAuthenticate,
            CancellationToken cancellationToken)
        {
            var problem = new ProblemDetails
            {
                Type = errorType,
                Title = title,
                Status = statusCode,
                Detail = detail,
                Instance = httpContext.Request.Path.Value,
            };

            problem.Extensions[@"code"] = errorCode;
            problem.Extensions[@"traceId"] = correlationId;

            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;
            httpContext.Response.Headers[Constants.Headers.CorrelationId] = correlationId;
            if (includeWwwAuthenticate)
            {
                httpContext.Response.Headers.WWWAuthenticate = BearerInvalidTokenChallenge;
            }

            await httpContext.Response.WriteAsJsonAsync(
                problem,
                options: null,
                contentType: Constants.ContentTypes.ProblemJson,
                cancellationToken: cancellationToken);

            return TypedResults.Empty;
        }

        private static bool IsServicePrincipal(ClaimsPrincipal principal)
        {
            var clientId = principal.FindFirst(Constants.Claims.ClientId)?.Value;
            if (String.Equals(clientId, G3ServiceClient, StringComparison.Ordinal)
                || String.Equals(clientId, G4ServiceClient, StringComparison.Ordinal))
            {
                return true;
            }

            return !String.IsNullOrWhiteSpace(clientId)
                && String.Equals(principal.FindFirst(Constants.Claims.Subject)?.Value, clientId, StringComparison.Ordinal)
                && !principal.HasClaim(claim => claim.Type == Constants.Claims.SessionId);
        }

        private static bool HasValidIntegrationUserAudience(ClaimsPrincipal principal)
        {
            var audiences = principal.FindAll(Constants.Claims.Audience)
                .SelectMany(GetClaimValues)
                .ToArray();

            if (audiences.Length == 0)
            {
                return true;
            }

            return audiences.Length == 1
                && String.Equals(audiences[0], IdentityAudience, StringComparison.Ordinal);
        }

        private static bool HasValidIntegrationUserScope(ClaimsPrincipal principal)
        {
            var scopes = principal.FindAll(Constants.Claims.Scope)
                .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .ToArray();

            if (scopes.Length == 0)
            {
                return true;
            }

            return scopes.Contains(IdentityScope, StringComparer.Ordinal);
        }

        private static IEnumerable<string> GetClaimValues(Claim claim)
        {
            if (!claim.Value.StartsWith(@"[", StringComparison.Ordinal))
            {
                return new[] { claim.Value };
            }

            try
            {
                return JsonSerializer.Deserialize<string[]>(claim.Value) ?? Array.Empty<string>();
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
        }

        private static string GetServiceActorId(ClaimsPrincipal principal)
        {
            var clientId = principal.FindFirst(Constants.Claims.ClientId)?.Value
                ?? principal.FindFirst(Constants.Claims.Subject)?.Value;

            if (String.Equals(clientId, G3ServiceClient, StringComparison.Ordinal))
            {
                return G3ServiceClient;
            }

            if (String.Equals(clientId, G4ServiceClient, StringComparison.Ordinal))
            {
                return G4ServiceClient;
            }

            return UnknownActorId;
        }

        private static bool IsSupportedDelegationModule(string module)
        {
            return String.Equals(module, DeportivaModule, StringComparison.Ordinal)
                || String.Equals(module, SociosModule, StringComparison.Ordinal);
        }

        private static bool IsSupportedContactChannelType(string channelType)
        {
            return String.Equals(channelType, EmailChannelType, StringComparison.Ordinal)
                || String.Equals(channelType, PhoneChannelType, StringComparison.Ordinal);
        }

        private static string SanitizeOpaqueUserIdForAudit(string? userId)
        {
            if (IsValidUserId(userId) && userId!.Length <= MaximumIdentifierLength)
            {
                return userId;
            }

            return InvalidTargetId;
        }

        private static async Task RecordVerificationAuditAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            string actorId,
            string targetUserId,
            string auditServiceResult,
            AuditEventResult persistenceResult,
            string correlationId,
            CancellationToken cancellationToken)
        {
            var safeActorId = String.Equals(actorId, G3ServiceClient, StringComparison.Ordinal)
                ? actorId
                : UnknownActorId;
            var safeTargetId = SanitizeOpaqueUserIdForAudit(targetUserId);

            var auditService = httpContext.RequestServices.GetService<IAuditService>();
            auditService?.RecordVerification(safeActorId, safeTargetId, auditServiceResult, correlationId);

            await PersistAuditEventAsync(
                httpContext,
                dbContext,
                AuditEventType.IdentityVerification,
                safeActorId,
                safeTargetId,
                persistenceResult,
                correlationId,
                cancellationToken);
        }

        private static async Task RecordDelegationAuditAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            string guardianUserId,
            string subjectUserId,
            string auditServiceResult,
            AuditEventResult persistenceResult,
            string correlationId,
            CancellationToken cancellationToken)
        {
            var safeActorId = SanitizeOpaqueUserIdForAudit(guardianUserId);
            var safeTargetId = SanitizeOpaqueUserIdForAudit(subjectUserId);

            var auditService = httpContext.RequestServices.GetService<IAuditService>();
            auditService?.RecordDelegation(safeActorId, safeTargetId, auditServiceResult, correlationId);

            await PersistAuditEventAsync(
                httpContext,
                dbContext,
                AuditEventType.GuardianDelegation,
                safeActorId,
                safeTargetId,
                persistenceResult,
                correlationId,
                cancellationToken);
        }

        private static async Task RecordContactsLookupAuditAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            string actorId,
            int requestedCount,
            string auditServiceResult,
            AuditEventResult persistenceResult,
            string correlationId,
            CancellationToken cancellationToken)
        {
            var safeActorId = String.Equals(actorId, G4ServiceClient, StringComparison.Ordinal)
                ? actorId
                : UnknownActorId;
            var clampedCount = Math.Clamp(requestedCount, 0, MaximumLookupBatchSize);
            var batchTarget = $@"batch:{clampedCount}";

            var auditService = httpContext.RequestServices.GetService<IAuditService>();
            auditService?.RecordContactsLookup(safeActorId, clampedCount, auditServiceResult, correlationId);

            await PersistAuditEventAsync(
                httpContext,
                dbContext,
                AuditEventType.ContactsLookup,
                safeActorId,
                batchTarget,
                persistenceResult,
                correlationId,
                cancellationToken);
        }

        private static async Task RecordAccessDeniedAuditAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            string actorId,
            string targetRoute,
            string correlationId,
            CancellationToken cancellationToken)
        {
            var safeActorId = String.IsNullOrWhiteSpace(actorId) ? UnknownActorId : actorId;

            var auditService = httpContext.RequestServices.GetService<IAuditService>();
            auditService?.Record(@"access_denied", safeActorId, targetRoute, @"denied", correlationId);

            await PersistAuditEventAsync(
                httpContext,
                dbContext,
                AuditEventType.AccessDenied,
                safeActorId,
                targetRoute,
                AuditEventResult.Denied,
                correlationId,
                cancellationToken);
        }

        private static async Task PersistAuditEventAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            AuditEventType eventType,
            string actorId,
            string targetId,
            AuditEventResult result,
            string correlationId,
            CancellationToken cancellationToken)
        {
            var timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            var auditEvent = new AuditEvent
            {
                EventId = $@"{AuditEventIdPrefix}{Guid.NewGuid():N}",
                Type = eventType,
                ActorId = actorId,
                TargetId = targetId,
                Result = result,
                CorrelationId = correlationId,
                Timestamp = timeProvider.GetUtcNow(),
            };

            dbContext.AuditEvents.Add(auditEvent);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        private sealed class AuthenticatedCaller
        {
            internal AuthenticatedCaller(MockPersona persona, ResolvedSession session)
            {
                Persona = persona;
                Session = session;
            }

            internal MockPersona Persona { get; }

            internal ResolvedSession Session { get; }
        }

        private sealed class ResolvedSession
        {
            internal ResolvedSession(
                string sessionId,
                DateTimeOffset authenticatedAt,
                DateTimeOffset expiresAt,
                IReadOnlyList<string> authenticationMethods)
            {
                SessionId = sessionId;
                AuthenticatedAt = authenticatedAt;
                ExpiresAt = expiresAt;
                AuthenticationMethods = authenticationMethods;
            }

            internal string SessionId { get; }

            internal DateTimeOffset AuthenticatedAt { get; }

            internal DateTimeOffset ExpiresAt { get; }

            internal IReadOnlyList<string> AuthenticationMethods { get; }
        }

        private sealed class MeResponse
        {
            public string UserId { get; set; } = String.Empty;

            public string DisplayName { get; set; } = String.Empty;

            public string Email { get; set; } = String.Empty;

            public bool EmailVerified { get; set; }

            public bool PhoneVerified { get; set; }

            public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();

            public IReadOnlyList<string> Permissions { get; set; } = Array.Empty<string>();

            public string SessionId { get; set; } = String.Empty;

            public DateTimeOffset AuthenticatedAt { get; set; }

            public DateTimeOffset ExpiresAt { get; set; }

            public IReadOnlyList<string> AuthenticationMethods { get; set; } = Array.Empty<string>();
        }

        private sealed class UserSummaryResponse
        {
            public string UserId { get; set; } = String.Empty;

            public string DisplayName { get; set; } = String.Empty;

            public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();

            public bool Active { get; set; }
        }

        private sealed class UserLookupRequest
        {
            public IReadOnlyList<string>? UserIds { get; set; }
        }

        private sealed class UserLookupResponse
        {
            public IReadOnlyList<UserSummaryResponse> Users { get; set; } = Array.Empty<UserSummaryResponse>();

            public IReadOnlyList<string> Missing { get; set; } = Array.Empty<string>();
        }

        private sealed class IdentityVerificationResponse
        {
            public string UserId { get; set; } = String.Empty;

            public string Status { get; set; } = String.Empty;
        }

        private sealed class DelegationResponse
        {
            public string SubjectUserId { get; set; } = String.Empty;

            public string Status { get; set; } = String.Empty;

            public IReadOnlyList<string> Modules { get; set; } = Array.Empty<string>();
        }

        private sealed class ContactsLookupRequest
        {
            public string? Purpose { get; set; }

            public IReadOnlyList<string>? UserIds { get; set; }
        }

        private sealed class ContactsLookupResponse
        {
            public IReadOnlyList<ContactEntryResponse> Items { get; set; } = Array.Empty<ContactEntryResponse>();
        }

        private sealed class ContactEntryResponse
        {
            public string UserId { get; set; } = String.Empty;

            public IReadOnlyList<ContactChannelResponse> Channels { get; set; } = Array.Empty<ContactChannelResponse>();
        }

        private sealed class ContactChannelResponse
        {
            public string Type { get; set; } = String.Empty;

            public string Address { get; set; } = String.Empty;

            public bool Verified { get; set; }

            public DateTimeOffset ConsentedAt { get; set; }
        }
    }
}
