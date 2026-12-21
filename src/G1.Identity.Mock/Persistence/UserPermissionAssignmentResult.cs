using G1.Identity.Mock.Persistence.Entities;

namespace G1.Identity.Mock.Persistence
{
    /// <summary>
    /// Resultado estructurado de una mutación sobre <see cref="UserPermissionAssignment"/>.
    /// </summary>
    public sealed class UserPermissionAssignmentResult
    {
        private UserPermissionAssignmentResult(
            UserPermissionMutationStatus status,
            UserPermissionAssignment? assignment,
            AuditEvent? auditEvent)
        {
            Status = status;
            Assignment = assignment;
            AuditEvent = auditEvent;
        }

        /// <summary>
        /// Estado final de la operación solicitada.
        /// </summary>
        public UserPermissionMutationStatus Status { get; }

        /// <summary>
        /// Indica si la operación modificó correctamente el estado de la asignación.
        /// </summary>
        public bool Succeeded =>
            Status == UserPermissionMutationStatus.Granted
            || Status == UserPermissionMutationStatus.Revoked;

        /// <summary>
        /// Asignación creada, existente o revocada cuando aplica; en caso contrario, <see langword="null"/>.
        /// </summary>
        public UserPermissionAssignment? Assignment { get; }

        /// <summary>
        /// Evento de auditoría registrado para la operación.
        /// </summary>
        public AuditEvent? AuditEvent { get; }

        /// <summary>
        /// Crea un resultado de concesión exitosa.
        /// </summary>
        /// <param name="assignment">Asignación creada.</param>
        /// <param name="auditEvent">Evento de auditoría asociado.</param>
        /// <returns>Resultado con estado <see cref="UserPermissionMutationStatus.Granted"/>.</returns>
        public static UserPermissionAssignmentResult Granted(
            UserPermissionAssignment assignment,
            AuditEvent auditEvent)
        {
            ArgumentNullException.ThrowIfNull(assignment);
            ArgumentNullException.ThrowIfNull(auditEvent);

            return new UserPermissionAssignmentResult(UserPermissionMutationStatus.Granted, assignment, auditEvent);
        }

        /// <summary>
        /// Crea un resultado indicando que la asignación ya se encontraba activa.
        /// </summary>
        /// <param name="existingAssignment">Asignación activa ya existente.</param>
        /// <param name="auditEvent">Evento de auditoría asociado.</param>
        /// <returns>Resultado con estado <see cref="UserPermissionMutationStatus.AlreadyActive"/>.</returns>
        public static UserPermissionAssignmentResult AlreadyActive(
            UserPermissionAssignment existingAssignment,
            AuditEvent auditEvent)
        {
            ArgumentNullException.ThrowIfNull(existingAssignment);
            ArgumentNullException.ThrowIfNull(auditEvent);

            return new UserPermissionAssignmentResult(UserPermissionMutationStatus.AlreadyActive, existingAssignment, auditEvent);
        }

        /// <summary>
        /// Crea un resultado indicando que el usuario objetivo no existe.
        /// </summary>
        /// <param name="auditEvent">Evento de auditoría asociado.</param>
        /// <returns>Resultado con estado <see cref="UserPermissionMutationStatus.UserNotFound"/>.</returns>
        public static UserPermissionAssignmentResult UserNotFound(AuditEvent auditEvent)
        {
            ArgumentNullException.ThrowIfNull(auditEvent);

            return new UserPermissionAssignmentResult(UserPermissionMutationStatus.UserNotFound, null, auditEvent);
        }

        /// <summary>
        /// Crea un resultado de revocación exitosa.
        /// </summary>
        /// <param name="assignment">Asignación revocada.</param>
        /// <param name="auditEvent">Evento de auditoría asociado.</param>
        /// <returns>Resultado con estado <see cref="UserPermissionMutationStatus.Revoked"/>.</returns>
        public static UserPermissionAssignmentResult Revoked(
            UserPermissionAssignment assignment,
            AuditEvent auditEvent)
        {
            ArgumentNullException.ThrowIfNull(assignment);
            ArgumentNullException.ThrowIfNull(auditEvent);

            return new UserPermissionAssignmentResult(UserPermissionMutationStatus.Revoked, assignment, auditEvent);
        }

        /// <summary>
        /// Crea un resultado indicando que no existía una asignación activa que revocar.
        /// </summary>
        /// <param name="auditEvent">Evento de auditoría asociado.</param>
        /// <returns>Resultado con estado <see cref="UserPermissionMutationStatus.NotFound"/>.</returns>
        public static UserPermissionAssignmentResult NotFound(AuditEvent auditEvent)
        {
            ArgumentNullException.ThrowIfNull(auditEvent);

            return new UserPermissionAssignmentResult(UserPermissionMutationStatus.NotFound, null, auditEvent);
        }
    }
}
