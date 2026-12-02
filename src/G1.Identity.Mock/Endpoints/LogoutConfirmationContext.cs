using System.Collections.Concurrent;
using System.Security.Cryptography;
using G1.Identity.Mock.Auth;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;

namespace G1.Identity.Mock.Endpoints
{
    internal interface ILogoutConfirmationContextStore
    {
        string Create(string userId, string? browserId, OpenIddictRequest request, IReadOnlyCollection<string> sessionIds, RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint? hint, HttpContext context);

        bool TryRestore(string confirmationId, HttpContext context, out OpenIddictRequest? request);

        bool TryConsume(string confirmationId, string userId, string? browserId, string sessionId, HttpContext httpContext, out string? clientId, out RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint? hint);
    }

    internal sealed class LogoutConfirmationContextStore : ILogoutConfirmationContextStore
    {
        private readonly ConcurrentDictionary<string, ConfirmationContext> _contexts = new(StringComparer.Ordinal);
        private readonly TimeProvider _time;

        public LogoutConfirmationContextStore(TimeProvider time)
        {
            _time = time ?? throw new ArgumentNullException(nameof(time));
        }

        public string Create(string userId, string? browserId, OpenIddictRequest request, IReadOnlyCollection<string> sessionIds, RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint? hint, HttpContext context)
        {
            ArgumentNullException.ThrowIfNull(sessionIds);
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(context);
            RemoveExpired();

            string identifier;
            do
            {
                identifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            }
            while (!_contexts.TryAdd(identifier, new ConfirmationContext(
                userId,
                browserId,
                CreateBrowserBinding(context),
                new OpenIddictRequest(request.GetParameters()),
                sessionIds.ToHashSet(StringComparer.Ordinal),
                hint,
                _time.GetUtcNow().Add(Constants.Selector.BindingLifetime))));

            return identifier;
        }

        public bool TryConsume(string confirmationId, string userId, string? browserId, string sessionId, HttpContext httpContext, out string? clientId, out RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint? hint)
        {
            clientId = null;
            hint = null;
            if (string.IsNullOrWhiteSpace(confirmationId)
                || string.IsNullOrWhiteSpace(sessionId)
                || !_contexts.TryGetValue(confirmationId, out var confirmation)
                || confirmation.ExpiresAt <= _time.GetUtcNow()
                || !string.Equals(confirmation.UserId, userId, StringComparison.Ordinal)
                || !string.Equals(confirmation.BrowserId, browserId, StringComparison.Ordinal)
                || !HasBrowserBinding(httpContext, confirmation.BrowserBinding)
                || !confirmation.SessionIds.Contains(sessionId))
            {
                RemoveExpired();
                return false;
            }

            if (!_contexts.TryRemove(confirmationId, out var consumed))
            {
                return false;
            }

            DeleteBrowserBinding(httpContext, consumed.BrowserBinding);
            clientId = consumed.Request.ClientId;
            hint = consumed.Hint;
            return true;
        }

        public bool TryRestore(string confirmationId, HttpContext httpContext, out OpenIddictRequest? request)
        {
            request = null;
            if (string.IsNullOrWhiteSpace(confirmationId)
                || !_contexts.TryGetValue(confirmationId, out var context)
                || context.ExpiresAt <= _time.GetUtcNow()
                || !HasBrowserBinding(httpContext, context.BrowserBinding))
            {
                if (_contexts.TryGetValue(confirmationId, out var expired)
                    && expired.ExpiresAt <= _time.GetUtcNow()
                    && _contexts.TryRemove(confirmationId, out expired)
                    && HasBrowserBinding(httpContext, expired.BrowserBinding))
                {
                    DeleteBrowserBinding(httpContext, expired.BrowserBinding);
                }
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

        private static string CreateBrowserBinding(HttpContext context)
        {
            var value = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            context.Response.Cookies.Append($"logout_confirm_{value}", value, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Path = "/connect/logout",
                Expires = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().Add(Constants.Selector.BindingLifetime),
                IsEssential = true,
            });
            return value;
        }

        private static bool HasBrowserBinding(HttpContext context, string binding) =>
            string.Equals(context.Request.Cookies[$"logout_confirm_{binding}"], binding, StringComparison.Ordinal);

        private static void DeleteBrowserBinding(HttpContext context, string binding) =>
            context.Response.Cookies.Delete($"logout_confirm_{binding}", new CookieOptions
            {
                Path = "/connect/logout",
                Secure = true,
                SameSite = SameSiteMode.Lax,
            });

        private sealed record ConfirmationContext(
            string UserId,
            string? BrowserId,
            string BrowserBinding,
            OpenIddictRequest Request,
            HashSet<string> SessionIds,
            RestoreLogoutConfirmationRequestHandler.ValidatedLogoutHint? Hint,
            DateTimeOffset ExpiresAt);
    }
}
