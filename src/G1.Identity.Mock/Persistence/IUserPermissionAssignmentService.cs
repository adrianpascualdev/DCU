namespace G1.Identity.Mock.Persistence
{
    /// <summary>
    /// Fuente compartida de lectura, concesión y revocación de permisos directos de usuario (D-018),
    /// reutilizable por emisión de claims, <c>/me</c>, autenticación del mock y autorización.
    /// </summary>
    public interface IUserPermissionAssignmentService
    {
        /// <summary>
        /// Consulta los códigos de permiso activos (<c>RevokedAtUtc == null</c>) asignados directamente a un usuario,
        /// ordenados de forma determinista y sin deducir permisos desde roles.
        /// </summary>
        /// <param name="userId">Identificador opaco del usuario.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Lista ordenada y deduplicada de códigos de permiso activos.</returns>
        Task<IReadOnlyList<string>> GetActivePermissionsAsync(
            string userId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Consulta por lote los códigos de permiso activos (<c>RevokedAtUtc == null</c>)
        /// de un conjunto de usuarios, sin deducir permisos desde roles.
        /// </summary>
        /// <param name="userIds">Colección de identificadores opacos de usuario.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Diccionario de identificadores de usuario a sus códigos de permiso activos ordenados.</returns>
        Task<IReadOnlyDictionary<string, string[]>> GetActivePermissionsByUsersAsync(
            IReadOnlyCollection<string> userIds,
            CancellationToken cancellationToken);

        /// <summary>
        /// Determina si un usuario posee actualmente una asignación directa activa para un permiso concreto.
        /// </summary>
        /// <param name="userId">Identificador opaco del usuario.</param>
        /// <param name="permissionCode">Código estable del permiso.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns><see langword="true"/> si existe una asignación activa; en caso contrario, <see langword="false"/>.</returns>
        Task<bool> HasActivePermissionAsync(
            string userId,
            string permissionCode,
            CancellationToken cancellationToken);

        /// <summary>
        /// Concede explícitamente un permiso directo a un usuario evitando duplicados activos
        /// y registrando un evento de auditoría sin datos sensibles.
        /// </summary>
        /// <param name="userId">Identificador opaco del usuario objetivo.</param>
        /// <param name="permissionCode">Código estable del permiso a conceder.</param>
        /// <param name="actorId">Identificador opaco del actor que concede el permiso (por ejemplo, <c>usr_...</c> o <c>system</c>).</param>
        /// <param name="correlationId">Identificador de correlación para trazabilidad.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Resultado estructurado de la concesión junto con la asignación y el evento de auditoría.</returns>
        Task<UserPermissionAssignmentResult> GrantAsync(
            string userId,
            string permissionCode,
            string actorId,
            string correlationId,
            CancellationToken cancellationToken);

        /// <summary>
        /// Revoca la asignación directa activa de un permiso para un usuario
        /// y registra un evento de auditoría sin datos sensibles.
        /// </summary>
        /// <param name="userId">Identificador opaco del usuario objetivo.</param>
        /// <param name="permissionCode">Código estable del permiso a revocar.</param>
        /// <param name="actorId">Identificador opaco del actor que revoca el permiso (por ejemplo, <c>usr_...</c> o <c>system</c>).</param>
        /// <param name="correlationId">Identificador de correlación para trazabilidad.</param>
        /// <param name="cancellationToken">Token de cancelación.</param>
        /// <returns>Resultado estructurado de la revocación junto con la asignación y el evento de auditoría.</returns>
        Task<UserPermissionAssignmentResult> RevokeAsync(
            string userId,
            string permissionCode,
            string actorId,
            string correlationId,
            CancellationToken cancellationToken);
    }
}
