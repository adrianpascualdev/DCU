using G1.Identity.Mock.Models;

namespace G1.Identity.Mock.Abstractions
{
    /// <summary>
    /// Registra eventos de seguridad minimizados para comprobaciones del mock.
    /// </summary>
    internal interface IAuditService
    {
        /// <summary>
        /// Registra un evento sin incluir tokens ni datos personales.
        /// </summary>
        void Record(string eventType, string actorUserId, string targetId, string result, string correlationId);

        /// <summary>Registra la verificación de una identidad con un objetivo opaco.</summary>
        void RecordVerification(string actorId, string userId, string result, string correlationId);

        /// <summary>Registra la consulta de una delegación sin datos de la persona.</summary>
        void RecordDelegation(string guardianUserId, string subjectUserId, string result, string correlationId);

        /// <summary>Registra solo el tamaño de un lote de contactos, nunca sus direcciones o identificadores.</summary>
        void RecordContactsLookup(string actorId, int requestedCount, string result, string correlationId);

        /// <summary>
        /// Obtiene una copia ordenada de los eventos registrados.
        /// </summary>
        IReadOnlyList<AuditEvent> List();

        /// <summary>
        /// Elimina los eventos para restaurar los fixtures del mock.
        /// </summary>
        void Reset();
    }
}
