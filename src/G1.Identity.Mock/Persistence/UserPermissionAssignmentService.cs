using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace G1.Identity.Mock.Persistence
{
    /// <summary>
    /// Implementación persistente de <see cref="IUserPermissionAssignmentService"/> sobre <see cref="G1IdentityDbContext"/>.
    /// </summary>
    /// <remarks>
    /// Garantiza la unicidad de asignaciones activas (<c>RevokedAtUtc == null</c>) por (<c>UserId</c>, <c>PermissionCode</c>),
    /// no deduce permisos de roles y registra eventos <see cref="AuditEvent"/> minimizados en altas y revocaciones.
    /// </remarks>
    internal sealed class UserPermissionAssignmentService : IUserPermissionAssignmentService
    {
        private const string AssignmentIdPrefix = @"asg_";
        private const string AuditEventIdPrefix = @"evt_";
        private const string PermissionGrantedEventName = @"permission_granted";
        private const string PermissionRevokedEventName = @"permission_revoked";
        private const string UnknownActorId = @"unknown";
        private const int MaximumActorIdLength = 128;

        private readonly G1IdentityDbContext _dbContext;
        private readonly TimeProvider _timeProvider;
        private readonly IAuditService? _auditService;
        private readonly ILogger<UserPermissionAssignmentService>? _logger;

        /// <summary>
        /// Inicializa una nueva instancia de <see cref="UserPermissionAssignmentService"/>.
        /// </summary>
        /// <param name="dbContext">Contexto de base de datos del mock de identidad.</param>
        /// <param name="timeProvider">Proveedor de tiempo UTC.</param>
        /// <param name="auditService">Servicio opcional de auditoría en memoria.</param>
        /// <param name="logger">Registrador opcional para trazas estructuradas.</param>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="dbContext"/> es nulo.
        /// </exception>
        public UserPermissionAssignmentService(
            G1IdentityDbContext dbContext,
            TimeProvider? timeProvider = null,
            IAuditService? auditService = null,
            ILogger<UserPermissionAssignmentService>? logger = null)
        {
            ArgumentNullException.ThrowIfNull(dbContext);

            _dbContext = dbContext;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _auditService = auditService;
            _logger = logger;
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">
        /// Se produce cuando <paramref name="userId"/> es nulo o está en blanco.
        /// </exception>
        public async Task<IReadOnlyList<string>> GetActivePermissionsAsync(
            string userId,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);

            return await QueryActivePermissionsAsync(_dbContext, userId.Trim(), cancellationToken);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="userIds"/> es nulo.
        /// </exception>
        public async Task<IReadOnlyDictionary<string, string[]>> GetActivePermissionsByUsersAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(userIds);

            return await QueryActivePermissionsByUsersAsync(_dbContext, userIds, cancellationToken);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">
        /// Se produce cuando <paramref name="userId"/> o <paramref name="permissionCode"/> es nulo o está en blanco.
        /// </exception>
        public async Task<bool> HasActivePermissionAsync(
            string userId,
            string permissionCode,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            ArgumentException.ThrowIfNullOrWhiteSpace(permissionCode);

            var normalizedUserId = userId.Trim();
            var normalizedPermissionCode = permissionCode.Trim();

            return await _dbContext.UserPermissionAssignments
                .AsNoTracking()
                .AnyAsync(
                    assignment => assignment.UserId == normalizedUserId
                        && assignment.PermissionCode == normalizedPermissionCode
                        && assignment.RevokedAtUtc == null,
                    cancellationToken);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">
        /// Se produce cuando alguno de los argumentos de texto es nulo o está en blanco.
        /// </exception>
        public async Task<UserPermissionAssignmentResult> GrantAsync(
            string userId,
            string permissionCode,
            string actorId,
            string correlationId,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            ArgumentException.ThrowIfNullOrWhiteSpace(permissionCode);
            ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
            ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

            var normalizedUserId = userId.Trim();
            var normalizedPermissionCode = permissionCode.Trim();
            var safeActorId = SanitizeActorId(actorId);
            var normalizedCorrelationId = correlationId.Trim();
            var nowUtc = _timeProvider.GetUtcNow();

            var userExists = await _dbContext.MockPersonas
                .AsNoTracking()
                .AnyAsync(persona => persona.UserId == normalizedUserId, cancellationToken);

            if (!userExists)
            {
                var notFoundAudit = CreateAuditEvent(
                    AuditEventType.PermissionGranted,
                    safeActorId,
                    normalizedUserId,
                    AuditEventResult.Denied,
                    normalizedCorrelationId,
                    nowUtc,
                    normalizedPermissionCode,
                    assignmentId: null,
                    reason: @"user_not_found");

                _dbContext.AuditEvents.Add(notFoundAudit);
                await _dbContext.SaveChangesAsync(cancellationToken);
                RecordInAuditService(PermissionGrantedEventName, safeActorId, normalizedUserId, @"denied", normalizedCorrelationId);

                _logger?.LogWarning(
                    @"No se concedió el permiso {PermissionCode} porque el usuario {TargetUserId} no existe. CorrelationId={CorrelationId}",
                    normalizedPermissionCode,
                    normalizedUserId,
                    normalizedCorrelationId);

                return UserPermissionAssignmentResult.UserNotFound(notFoundAudit);
            }

            var existingActive = await _dbContext.UserPermissionAssignments
                .FirstOrDefaultAsync(
                    assignment => assignment.UserId == normalizedUserId
                        && assignment.PermissionCode == normalizedPermissionCode
                        && assignment.RevokedAtUtc == null,
                    cancellationToken);

            if (existingActive is not null)
            {
                var duplicateAudit = CreateAuditEvent(
                    AuditEventType.PermissionGranted,
                    safeActorId,
                    normalizedUserId,
                    AuditEventResult.Denied,
                    normalizedCorrelationId,
                    nowUtc,
                    normalizedPermissionCode,
                    existingActive.Id,
                    reason: @"duplicate_active_assignment");

                _dbContext.AuditEvents.Add(duplicateAudit);
                await _dbContext.SaveChangesAsync(cancellationToken);
                RecordInAuditService(PermissionGrantedEventName, safeActorId, normalizedUserId, @"denied", normalizedCorrelationId);

                _logger?.LogWarning(
                    @"Concesión duplicada rechazada para el permiso {PermissionCode} y el usuario {TargetUserId}. CorrelationId={CorrelationId}",
                    normalizedPermissionCode,
                    normalizedUserId,
                    normalizedCorrelationId);

                return UserPermissionAssignmentResult.AlreadyActive(existingActive, duplicateAudit);
            }

            var assignment = new UserPermissionAssignment
            {
                Id = $@"{AssignmentIdPrefix}{Guid.NewGuid():N}",
                UserId = normalizedUserId,
                PermissionCode = normalizedPermissionCode,
                AssignedAtUtc = nowUtc,
                RevokedAtUtc = null,
            };

            var auditEvent = CreateAuditEvent(
                AuditEventType.PermissionGranted,
                safeActorId,
                normalizedUserId,
                AuditEventResult.Success,
                normalizedCorrelationId,
                nowUtc,
                normalizedPermissionCode,
                assignment.Id,
                reason: null);

            _dbContext.UserPermissionAssignments.Add(assignment);
            _dbContext.AuditEvents.Add(auditEvent);
            await _dbContext.SaveChangesAsync(cancellationToken);

            RecordInAuditService(PermissionGrantedEventName, safeActorId, normalizedUserId, @"success", normalizedCorrelationId);

            _logger?.LogInformation(
                @"Permiso directo {PermissionCode} concedido al usuario {TargetUserId} con asignación {AssignmentId}. CorrelationId={CorrelationId}",
                normalizedPermissionCode,
                normalizedUserId,
                assignment.Id,
                normalizedCorrelationId);

            return UserPermissionAssignmentResult.Granted(assignment, auditEvent);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">
        /// Se produce cuando alguno de los argumentos de texto es nulo o está en blanco.
        /// </exception>
        public async Task<UserPermissionAssignmentResult> RevokeAsync(
            string userId,
            string permissionCode,
            string actorId,
            string correlationId,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            ArgumentException.ThrowIfNullOrWhiteSpace(permissionCode);
            ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
            ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

            var normalizedUserId = userId.Trim();
            var normalizedPermissionCode = permissionCode.Trim();
            var safeActorId = SanitizeActorId(actorId);
            var normalizedCorrelationId = correlationId.Trim();
            var nowUtc = _timeProvider.GetUtcNow();

            var activeAssignment = await _dbContext.UserPermissionAssignments
                .FirstOrDefaultAsync(
                    assignment => assignment.UserId == normalizedUserId
                        && assignment.PermissionCode == normalizedPermissionCode
                        && assignment.RevokedAtUtc == null,
                    cancellationToken);

            if (activeAssignment is null)
            {
                var notFoundAudit = CreateAuditEvent(
                    AuditEventType.PermissionRevoked,
                    safeActorId,
                    normalizedUserId,
                    AuditEventResult.Denied,
                    normalizedCorrelationId,
                    nowUtc,
                    normalizedPermissionCode,
                    assignmentId: null,
                    reason: @"active_assignment_not_found");

                _dbContext.AuditEvents.Add(notFoundAudit);
                await _dbContext.SaveChangesAsync(cancellationToken);
                RecordInAuditService(PermissionRevokedEventName, safeActorId, normalizedUserId, @"denied", normalizedCorrelationId);

                _logger?.LogWarning(
                    @"No se encontró una asignación activa del permiso {PermissionCode} para revocar al usuario {TargetUserId}. CorrelationId={CorrelationId}",
                    normalizedPermissionCode,
                    normalizedUserId,
                    normalizedCorrelationId);

                return UserPermissionAssignmentResult.NotFound(notFoundAudit);
            }

            activeAssignment.RevokedAtUtc = nowUtc;

            var auditEvent = CreateAuditEvent(
                AuditEventType.PermissionRevoked,
                safeActorId,
                normalizedUserId,
                AuditEventResult.Success,
                normalizedCorrelationId,
                nowUtc,
                normalizedPermissionCode,
                activeAssignment.Id,
                reason: null);

            _dbContext.AuditEvents.Add(auditEvent);
            await _dbContext.SaveChangesAsync(cancellationToken);

            RecordInAuditService(PermissionRevokedEventName, safeActorId, normalizedUserId, @"success", normalizedCorrelationId);

            _logger?.LogInformation(
                @"Permiso directo {PermissionCode} revocado al usuario {TargetUserId} en la asignación {AssignmentId}. CorrelationId={CorrelationId}",
                normalizedPermissionCode,
                normalizedUserId,
                activeAssignment.Id,
                normalizedCorrelationId);

            return UserPermissionAssignmentResult.Revoked(activeAssignment, auditEvent);
        }

        /// <summary>
        /// Consulta directamente en <see cref="G1IdentityDbContext"/> los permisos activos de un usuario
        /// exclusivamente a partir de <see cref="G1IdentityDbContext.UserPermissionAssignments"/>.
        /// </summary>
        /// <param name="dbContext">Contexto de base de datos.</param>
        /// <param name="userId">Identificador opaco del usuario.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Matriz ordenada y sin duplicados de códigos de permiso activos.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="dbContext"/> es nulo.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Se produce cuando <paramref name="userId"/> es nulo o está en blanco.
        /// </exception>
        internal static async Task<string[]> QueryActivePermissionsAsync(
            G1IdentityDbContext dbContext,
            string userId,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(dbContext);
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);

            var normalizedUserId = userId.Trim();

            var codes = await dbContext.UserPermissionAssignments
                .AsNoTracking()
                .Where(assignment => assignment.UserId == normalizedUserId && assignment.RevokedAtUtc == null)
                .Select(assignment => assignment.PermissionCode)
                .Distinct()
                .ToListAsync(cancellationToken);

            return codes
                .OrderBy(permissionCode => permissionCode, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>
        /// Consulta por lote directamente en <see cref="G1IdentityDbContext"/> los permisos activos de varios usuarios
        /// exclusivamente a partir de <see cref="G1IdentityDbContext.UserPermissionAssignments"/>.
        /// </summary>
        /// <param name="dbContext">Contexto de base de datos.</param>
        /// <param name="userIds">Colección de identificadores opacos de usuario.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Diccionario indexado por <c>UserId</c> con las matrices ordenadas de permisos activos.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="dbContext"/> o <paramref name="userIds"/> es nulo.
        /// </exception>
        internal static async Task<Dictionary<string, string[]>> QueryActivePermissionsByUsersAsync(
            G1IdentityDbContext dbContext,
            IReadOnlyCollection<string> userIds,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(dbContext);
            ArgumentNullException.ThrowIfNull(userIds);

            if (userIds.Count == 0)
            {
                return new Dictionary<string, string[]>(StringComparer.Ordinal);
            }

            var normalizedIds = userIds
                .Where(id => !String.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (normalizedIds.Count == 0)
            {
                return new Dictionary<string, string[]>(StringComparer.Ordinal);
            }

            var activeAssignments = await dbContext.UserPermissionAssignments
                .AsNoTracking()
                .Where(assignment => normalizedIds.Contains(assignment.UserId) && assignment.RevokedAtUtc == null)
                .ToListAsync(cancellationToken);

            return activeAssignments
                .GroupBy(assignment => assignment.UserId, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .Select(assignment => assignment.PermissionCode)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(permissionCode => permissionCode, StringComparer.Ordinal)
                        .ToArray(),
                    StringComparer.Ordinal);
        }

        private static AuditEvent CreateAuditEvent(
            AuditEventType eventType,
            string actorId,
            string targetUserId,
            AuditEventResult result,
            string correlationId,
            DateTimeOffset timestampUtc,
            string permissionCode,
            string? assignmentId,
            string? reason)
        {
            var auditEvent = new AuditEvent
            {
                EventId = $@"{AuditEventIdPrefix}{Guid.NewGuid():N}",
                Type = eventType,
                ActorId = actorId,
                TargetId = targetUserId,
                Result = result,
                CorrelationId = correlationId,
                Timestamp = timestampUtc,
            };

            auditEvent.AddMetadata(@"permissionCode", permissionCode);
            if (!String.IsNullOrWhiteSpace(assignmentId))
            {
                auditEvent.AddMetadata(@"assignmentId", assignmentId);
            }

            if (!String.IsNullOrWhiteSpace(reason))
            {
                auditEvent.AddMetadata(@"reason", reason);
            }

            return auditEvent;
        }

        private static string SanitizeActorId(string actorId)
        {
            var normalized = actorId.Trim();
            if (normalized.Length == 0
                || normalized.Length > MaximumActorIdLength
                || normalized.Contains('@', StringComparison.Ordinal)
                || normalized.Contains(@"token", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains(@"password", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains(@"secret", StringComparison.OrdinalIgnoreCase))
            {
                return UnknownActorId;
            }

            return normalized;
        }

        private void RecordInAuditService(
            string eventName,
            string actorId,
            string targetUserId,
            string result,
            string correlationId)
        {
            _auditService?.Record(eventName, actorId, targetUserId, result, correlationId);
        }
    }
}
