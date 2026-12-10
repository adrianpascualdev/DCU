using System.Collections.Concurrent;

using G1.Identity.Mock.Abstractions;
using G1.Identity.Mock.Models;

namespace G1.Identity.Mock.Services
{
    /// <inheritdoc />
    internal sealed class AuditService : IAuditService
    {
        private readonly ConcurrentQueue<AuditEvent> _events = new();
        private readonly TimeProvider _timeProvider;

        /// <summary>
        /// Inicializa el registro de auditoría con un proveedor de tiempo comprobable.
        /// </summary>
        public AuditService(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider;
        }

        /// <inheritdoc />
        public void Record(string eventType, string actorUserId, string targetId, string result, string correlationId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
            ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);
            ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
            ArgumentException.ThrowIfNullOrWhiteSpace(result);
            ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

            _events.Enqueue(new AuditEvent(
                eventType,
                actorUserId,
                targetId,
                result,
                correlationId,
                _timeProvider.GetUtcNow()));
        }

        /// <inheritdoc />
        public void RecordVerification(string actorId, string userId, string result, string correlationId)
        {
            Record(Constants.AuditEvents.IdentityVerification,
                actorId == "g3-service" ? actorId : "unknown",
                SafeUserId(userId), SafeResult(result), correlationId);
        }

        /// <inheritdoc />
        public void RecordDelegation(string guardianUserId, string subjectUserId, string result, string correlationId)
        {
            Record(Constants.AuditEvents.GuardianDelegation, SafeUserId(guardianUserId),
                SafeUserId(subjectUserId), SafeResult(result), correlationId);
        }

        /// <inheritdoc />
        public void RecordContactsLookup(string actorId, int requestedCount, string result, string correlationId)
        {
            Record(Constants.AuditEvents.ContactsLookup,
                actorId == "g4-service" ? actorId : "unknown",
                $"batch:{Math.Clamp(requestedCount, 0, 100)}", SafeResult(result), correlationId);
        }

        private static string SafeResult(string? result) => result switch
        {
            "success" or "active" or "inactive" or "not_found" or "denied"
                or "invalid" or "error" or "rate_limited" => result,
            _ => "error",
        };

        private static string SafeUserId(string? value)
        {
            return value is not null
                && value.StartsWith("usr_", StringComparison.Ordinal)
                && value.Length is > 4 and <= 128
                && value.AsSpan(4).IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-".AsSpan()) < 0
                ? value
                : "invalid";
        }

        /// <inheritdoc />
        public IReadOnlyList<AuditEvent> List()
        {
            return _events.ToArray();
        }

        /// <inheritdoc />
        public void Reset()
        {
            _events.Clear();
        }
    }
}
