using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;

namespace G1.Identity.Mock.Endpoints
{
    internal interface ILogoutConfirmationContextStore
    {
        string Create(string? userId, string? browserId, OpenIddictRequest request, IReadOnlyCollection<string> sessionIds);

        bool TryRestore(string confirmationId, out OpenIddictRequest? request);

        bool TryConsume(string confirmationId, string? userId, string? browserId, string sessionId, out string? clientId);
    }

    internal sealed class LogoutConfirmationContextStore : ILogoutConfirmationContextStore
    {
        private readonly ConcurrentDictionary<string, ConfirmationContext> _contexts = new(StringComparer.Ordinal);
        private readonly TimeProvider _time;

        public LogoutConfirmationContextStore(TimeProvider time)
        {
            _time = time ?? throw new ArgumentNullException(nameof(time));
        }

        public string Create(string? userId, string? browserId, OpenIddictRequest request, IReadOnlyCollection<string> sessionIds)
        {
            ArgumentNullException.ThrowIfNull(sessionIds);
            ArgumentNullException.ThrowIfNull(request);
            RemoveExpired();

            string identifier;
            do
            {
                identifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            }
            while (!_contexts.TryAdd(identifier, new ConfirmationContext(
                userId,
                browserId,
                new OpenIddictRequest(request.GetParameters()),
                sessionIds.ToHashSet(StringComparer.Ordinal),
                _time.GetUtcNow().Add(Constants.Selector.BindingLifetime))));

            return identifier;
        }

        public bool TryConsume(string confirmationId, string? userId, string? browserId, string sessionId, out string? clientId)
        {
            clientId = null;
            if (string.IsNullOrWhiteSpace(confirmationId)
                || string.IsNullOrWhiteSpace(sessionId)
                || !_contexts.TryGetValue(confirmationId, out var context)
                || context.ExpiresAt <= _time.GetUtcNow()
                || !string.Equals(context.UserId, userId, StringComparison.Ordinal)
                || !string.Equals(context.BrowserId, browserId, StringComparison.Ordinal)
                || !context.SessionIds.Contains(sessionId))
            {
                return false;
            }

            if (!_contexts.TryRemove(confirmationId, out var consumed))
            {
                return false;
            }

            clientId = consumed.Request.ClientId;
            return true;
        }

        public bool TryRestore(string confirmationId, out OpenIddictRequest? request)
        {
            request = null;
            if (string.IsNullOrWhiteSpace(confirmationId)
                || !_contexts.TryGetValue(confirmationId, out var context)
                || context.ExpiresAt <= _time.GetUtcNow())
            {
                return false;
            }

            request = new OpenIddictRequest(context.Request.GetParameters());
            return true;
        }

        private void RemoveExpired()
        {
            var now = _time.GetUtcNow();
            foreach (var pair in _contexts)
            {
                if (pair.Value.ExpiresAt <= now)
                {
                    _contexts.TryRemove(pair.Key, out _);
                }
            }
        }

        private sealed record ConfirmationContext(
            string? UserId,
            string? BrowserId,
            OpenIddictRequest Request,
            HashSet<string> SessionIds,
            DateTimeOffset ExpiresAt);
    }
}
