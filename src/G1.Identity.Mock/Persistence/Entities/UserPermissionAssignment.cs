namespace G1.Identity.Mock.Persistence.Entities
{
    /// <summary>
    /// Asignación directa y auditable de un permiso interno de G1 a una persona (D-018).
    /// </summary>
    /// <remarks>
    /// Es independiente de <see cref="RolePermission"/> y de <see cref="RoleAssignment"/>:
    /// los permisos efectivos de usuario se conceden explícitamente y nunca se deducen de roles.
    /// Solo las asignaciones con <see cref="RevokedAtUtc"/> nulo están activas.
    /// </remarks>
    public sealed class UserPermissionAssignment
    {
        /// <summary>
        /// Identificador opaco único de la asignación de permiso (prefijo <c>asg_</c>).
        /// </summary>
        public string Id { get; set; } = String.Empty;

        /// <summary>
        /// Identificador opaco de la persona titular del permiso (FK lógica y relacional a <see cref="MockPersona.UserId"/>).
        /// </summary>
        public string UserId { get; set; } = String.Empty;

        /// <summary>
        /// Código estable del permiso concedido explícitamente.
        /// </summary>
        public string PermissionCode { get; set; } = String.Empty;

        /// <summary>
        /// Fecha y hora UTC en la que se concedió la asignación.
        /// </summary>
        public DateTimeOffset AssignedAtUtc { get; set; }

        /// <summary>
        /// Fecha y hora UTC en la que se revocó la asignación; <see langword="null"/> si sigue activa.
        /// </summary>
        public DateTimeOffset? RevokedAtUtc { get; set; }

        /// <summary>
        /// Indica si la asignación de permiso está activa (no revocada).
        /// </summary>
        /// <returns><see langword="true"/> cuando <see cref="RevokedAtUtc"/> es nulo; en caso contrario, <see langword="false"/>.</returns>
        public bool IsActive()
        {
            return RevokedAtUtc is null;
        }
    }
}
