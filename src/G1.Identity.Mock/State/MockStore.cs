using System.Security.Cryptography;
using G1.Identity.Mock.Settings;
using Microsoft.Extensions.Options;

namespace G1.Identity.Mock.State;

internal enum SessionStatus
{
    Active,
    Revoked,
    Expired,
}

internal sealed class MockSession
{
    public required string SessionId { get; init; }
    public required string UserId { get; init; }
    public required string ClientId { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset AbsoluteExpiresAt { get; init; }
    public required string DeviceLabel { get; init; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public SessionStatus Status { get; set; } = SessionStatus.Active;
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevocationReason { get; set; }
}

internal sealed record AuthorizationCode(
    string Code,
    string ClientId,
    string RedirectUri,
    string CodeChallenge,
    IReadOnlyList<string> Scopes,
    string Nonce,
    string SessionId,
    string UserId,
    DateTimeOffset ExpiresAt)
{
    public bool Used { get; set; }
}

internal enum RefreshTokenStatus
{
    Active,
    Used,
    Revoked,
}

internal sealed class RefreshTokenEntry
{
    public required string Token { get; init; }
    public required string FamilyId { get; init; }
    public required string SessionId { get; init; }
    public required string UserId { get; init; }
    public required string ClientId { get; init; }
    public required IReadOnlyList<string> Scopes { get; init; }
    public required string Nonce { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public RefreshTokenStatus Status { get; set; } = RefreshTokenStatus.Active;
}

/// <summary>
/// Estado volátil del mock: sesiones, códigos, refresh tokens y access tokens revocados.
/// Se pierde al reiniciar y se vacía con el reset (ADR-0002).
/// </summary>
internal sealed class MockStore(TimeProvider timeProvider, IOptions<MockOptions> options, ILogger<MockStore> logger)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, MockSession> sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AuthorizationCode> codes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RefreshTokenEntry> refreshTokens = new(StringComparer.Ordinal);
    private readonly HashSet<string> revokedAccessTokenIds = new(StringComparer.Ordinal);
    private readonly MockLifetimeOptions lifetimes = options.Value.Lifetimes;

    public static string NewId(string prefix, int bytes = 16) => prefix + Base64UrlEncode(RandomNumberGenerator.GetBytes(bytes));

    public static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public MockSession CreateSession(string userId, string clientId, string deviceLabel)
    {
        var now = timeProvider.GetUtcNow();
        var absolute = now + lifetimes.SessionAbsolute;
        var session = new MockSession
        {
            SessionId = NewId("ses_"),
            UserId = userId,
            ClientId = clientId,
            CreatedAt = now,
            AbsoluteExpiresAt = absolute,
            DeviceLabel = deviceLabel,
            LastSeenAt = now,
            ExpiresAt = Min(now + lifetimes.SessionIdle, absolute),
        };

        lock (gate)
        {
            sessions[session.SessionId] = session;
        }

        return session;
    }

    /// <summary>Comprueba que la sesión está activa y registra actividad (expiración deslizante acotada por la absoluta).</summary>
    public MockSession? TouchActiveSession(string? sessionId, string? userId)
    {
        if (sessionId is null || userId is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionId, out var session) || session.UserId != userId)
            {
                return null;
            }

            if (session.Status == SessionStatus.Active && (now >= session.ExpiresAt || now >= session.AbsoluteExpiresAt))
            {
                session.Status = SessionStatus.Expired;
                RevokeRefreshTokensLocked(session.SessionId);
            }

            if (session.Status != SessionStatus.Active)
            {
                return null;
            }

            session.LastSeenAt = now;
            session.ExpiresAt = Min(now + lifetimes.SessionIdle, session.AbsoluteExpiresAt);
            return session;
        }
    }

    public MockSession? FindSession(string sessionId)
    {
        lock (gate)
        {
            return sessions.GetValueOrDefault(sessionId);
        }
    }

    public IReadOnlyList<MockSession> ListActiveSessions(string userId)
    {
        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            return sessions.Values
                .Where(session => session.UserId == userId && session.Status == SessionStatus.Active && now < session.ExpiresAt)
                .OrderByDescending(session => session.CreatedAt)
                .ToList();
        }
    }

    /// <summary>Revoca una sesión y sus refresh tokens. Es idempotente.</summary>
    public void RevokeSession(string sessionId, string reason)
    {
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionId, out var session))
            {
                return;
            }

            if (session.Status == SessionStatus.Active)
            {
                session.Status = SessionStatus.Revoked;
                session.RevokedAt = timeProvider.GetUtcNow();
                session.RevocationReason = reason;
            }

            RevokeRefreshTokensLocked(sessionId);
        }

        logger.LogInformation("Auditoría: sesión {SessionId} revocada ({Reason}).", sessionId, reason);
    }

    public void RevokeAllSessions(string userId, string? exceptSessionId, string reason)
    {
        List<string> sessionIds;
        lock (gate)
        {
            sessionIds = sessions.Values
                .Where(session => session.UserId == userId && session.SessionId != exceptSessionId)
                .Select(session => session.SessionId)
                .ToList();
        }

        foreach (var sessionId in sessionIds)
        {
            RevokeSession(sessionId, reason);
        }
    }

    public void AddCode(AuthorizationCode code)
    {
        lock (gate)
        {
            codes[code.Code] = code;
        }
    }

    /// <summary>Canjea un código de un solo uso. Devuelve <see langword="null"/> si no existe, caducó o ya se usó.</summary>
    public AuthorizationCode? RedeemCode(string code)
    {
        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            if (!codes.TryGetValue(code, out var entry))
            {
                return null;
            }

            if (entry.Used)
            {
                // Reutilización: se revocan los refresh tokens emitidos desde la misma sesión.
                RevokeRefreshTokensLocked(entry.SessionId);
                return null;
            }

            entry.Used = true;
            return now <= entry.ExpiresAt ? entry : null;
        }
    }

    public RefreshTokenEntry IssueRefreshToken(string familyId, string sessionId, string userId, string clientId, IReadOnlyList<string> scopes, string nonce)
    {
        var entry = new RefreshTokenEntry
        {
            Token = NewId("rt_", 32),
            FamilyId = familyId,
            SessionId = sessionId,
            UserId = userId,
            ClientId = clientId,
            Scopes = scopes,
            Nonce = nonce,
            ExpiresAt = timeProvider.GetUtcNow() + lifetimes.RefreshToken,
        };

        lock (gate)
        {
            refreshTokens[entry.Token] = entry;
        }

        return entry;
    }

    /// <summary>
    /// Consume un refresh token para rotarlo. Si se reutiliza uno ya rotado, revoca toda la familia.
    /// </summary>
    public RefreshTokenEntry? ConsumeRefreshToken(string token, string clientId)
    {
        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            if (!refreshTokens.TryGetValue(token, out var entry) || entry.ClientId != clientId)
            {
                return null;
            }

            if (entry.Status == RefreshTokenStatus.Used)
            {
                foreach (var member in refreshTokens.Values.Where(candidate => candidate.FamilyId == entry.FamilyId))
                {
                    member.Status = RefreshTokenStatus.Revoked;
                }

                logger.LogWarning("Auditoría: reutilización de refresh token; familia {FamilyId} revocada.", entry.FamilyId);
                return null;
            }

            if (entry.Status != RefreshTokenStatus.Active || now >= entry.ExpiresAt)
            {
                return null;
            }

            entry.Status = RefreshTokenStatus.Used;
            return entry;
        }
    }

    public void RevokeRefreshToken(string token, string clientId)
    {
        lock (gate)
        {
            if (refreshTokens.TryGetValue(token, out var entry) && entry.ClientId == clientId)
            {
                entry.Status = RefreshTokenStatus.Revoked;
            }
        }
    }

    public void RevokeAccessToken(string tokenId)
    {
        lock (gate)
        {
            revokedAccessTokenIds.Add(tokenId);
        }
    }

    public bool IsAccessTokenRevoked(string? tokenId)
    {
        if (tokenId is null)
        {
            return false;
        }

        lock (gate)
        {
            return revokedAccessTokenIds.Contains(tokenId);
        }
    }

    public void Reset()
    {
        lock (gate)
        {
            sessions.Clear();
            codes.Clear();
            refreshTokens.Clear();
            revokedAccessTokenIds.Clear();
        }

        logger.LogInformation("Auditoría: mock restaurado a los fixtures iniciales.");
    }

    private void RevokeRefreshTokensLocked(string sessionId)
    {
        foreach (var entry in refreshTokens.Values.Where(entry => entry.SessionId == sessionId))
        {
            entry.Status = RefreshTokenStatus.Revoked;
        }
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;
}
