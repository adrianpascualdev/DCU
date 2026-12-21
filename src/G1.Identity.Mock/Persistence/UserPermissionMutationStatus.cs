namespace G1.Identity.Mock.Persistence
{
    /// <summary>
    /// Resultado de una operación de concesión o revocación de permisos directos de usuario (D-018).
    /// </summary>
    public enum UserPermissionMutationStatus
    {
        /// <summary>
        /// La asignación directa de permiso se creó correctamente.
        /// </summary>
        Granted,

        /// <summary>
        /// Ya existía una asignación activa para la misma combinación de usuario y permiso.
        /// </summary>
        AlreadyActive,

        /// <summary>
        /// La persona indicada no existe en la persistencia del mock.
        /// </summary>
        UserNotFound,

        /// <summary>
        /// La asignación directa de permiso se revocó correctamente.
        /// </summary>
        Revoked,

        /// <summary>
        /// No existía ninguna asignación activa para revocar.
        /// </summary>
        NotFound
    }
}
