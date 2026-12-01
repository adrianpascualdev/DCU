using System.Security.Claims;
using System.Text.Json;
using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Exceptions;
using G1.Identity.Mock.Persistence;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace G1.Identity.Mock.Endpoints
{
    /// <summary>
    /// Publica los endpoints de identidad del usuario autenticado y de consulta mínima
    /// de resúmenes de terceros conforme al contrato OpenAPI v1 (T036 y T037).
    /// </summary>
    public static class IdentityEndpoints
    {
        private const string MePath = @"/api/v1/identity/me";
        private const string UserSummaryPath = @"/api/v1/identity/users/{userId}/summary";
        private const string UserLookupPath = @"/api/v1/identity/users/lookup";
        private const string GetCurrentIdentityOperationName = @"getCurrentIdentity";
        private const string GetUserSummaryOperationName = @"getUserSummary";
        private const string LookupUsersOperationName = @"lookupUsers";
        private const string IdentityTag = @"Identity";
        private const string UserIdPrefix = @"usr_";
        private const string SessionIdPrefix = @"ses_";
        private const int MinimumLookupBatchSize = 1;
        private const int MaximumLookupBatchSize = 100;

        /// <summary>
        /// Registra las rutas <c>GET /api/v1/identity/me</c>,
        /// <c>GET /api/v1/identity/users/{userId}/summary</c> y
        /// <c>POST /api/v1/identity/users/lookup</c> en el enrutador de la aplicación.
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
                .RequireAuthorization()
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

            return endpoints;
        }

        private static async Task<IResult> GetCurrentIdentityAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            ApplyIdentityResponseHeaders(httpContext);

            var userId = GetClaimedUserId(httpContext.User);
            var sessionId = GetClaimedSessionId(httpContext.User);
            if (String.IsNullOrWhiteSpace(userId)
                || String.IsNullOrWhiteSpace(sessionId)
                || !sessionId.StartsWith(SessionIdPrefix, StringComparison.Ordinal))
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.SessionInvalid, cancellationToken);
            }

            var persona = await dbContext.MockPersonas
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

            if (persona is null || !persona.CanAuthorize())
            {
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.SessionInvalid, cancellationToken);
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
                return await CreateProblemResultAsync(httpContext, Constants.ErrorCodes.SessionInvalid, cancellationToken);
            }

            var roles = await GetActiveRolesAsync(dbContext, persona.UserId, cancellationToken);
            var effectivePermissions = await GetEffectivePermissionsAsync(dbContext, persona, roles, cancellationToken);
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

            if (!await ValidateAuthenticatedCallerIfTrackedAsync(httpContext, dbContext, cancellationToken))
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

            if (!await ValidateAuthenticatedCallerIfTrackedAsync(httpContext, dbContext, cancellationToken))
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

        private static void ApplyIdentityResponseHeaders(HttpContext httpContext)
        {
            httpContext.Response.Headers[Constants.Headers.CacheControl] = Constants.Headers.NoStore;

            if (String.IsNullOrWhiteSpace(httpContext.Response.Headers[Constants.Headers.CorrelationId].ToString()))
            {
                var traceId = ProblemResponseWriter.GetTraceId(httpContext);
                var correlationId = String.IsNullOrWhiteSpace(traceId)
                    ? Guid.NewGuid().ToString(@"N")
                    : traceId;
                httpContext.Response.Headers[Constants.Headers.CorrelationId] = correlationId;
            }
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

        private static async Task<bool> ValidateAuthenticatedCallerIfTrackedAsync(
            HttpContext httpContext,
            G1IdentityDbContext dbContext,
            CancellationToken cancellationToken)
        {
            var callerUserId = GetClaimedUserId(httpContext.User);
            if (!String.IsNullOrWhiteSpace(callerUserId))
            {
                var callerPersona = await dbContext.MockPersonas
                    .AsNoTracking()
                    .FirstOrDefaultAsync(candidate => candidate.UserId == callerUserId, cancellationToken);

                if (callerPersona is not null && !callerPersona.CanAuthorize())
                {
                    return false;
                }
            }

            var callerSessionId = GetClaimedSessionId(httpContext.User);
            if (String.IsNullOrWhiteSpace(callerSessionId))
            {
                return true;
            }

            var dbSession = await dbContext.Sessions
                .AsNoTracking()
                .FirstOrDefaultAsync(candidate => candidate.SessionId == callerSessionId, cancellationToken);

            if (dbSession is null)
            {
                return true;
            }

            var timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            var now = timeProvider.GetUtcNow();

            return String.Equals(dbSession.UserId, callerUserId, StringComparison.Ordinal)
                && dbSession.Status == SessionStatus.Active
                && now < dbSession.ExpiresAt
                && now < dbSession.AbsoluteExpiresAt;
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
            G1IdentityDbContext dbContext,
            MockPersona persona,
            IReadOnlyCollection<string> activeRoles,
            CancellationToken cancellationToken)
        {
            if (!persona.EmailVerified || activeRoles.Count == 0)
            {
                return Array.Empty<string>();
            }

            return await dbContext.RolePermissions
                .AsNoTracking()
                .Where(rolePermission => rolePermission.Granted && activeRoles.Contains(rolePermission.RoleCode))
                .Select(rolePermission => rolePermission.PermissionCode)
                .Distinct()
                .OrderBy(permissionCode => permissionCode)
                .ToArrayAsync(cancellationToken);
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
    }
}
