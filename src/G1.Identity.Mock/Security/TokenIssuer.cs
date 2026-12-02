using G1.Identity.Client;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.Mock.Security;

internal sealed record IssuedTokens(string AccessToken, string? IdToken, string? RefreshToken, int ExpiresIn, string Scope);

/// <summary>
/// Emite los access e ID tokens firmados con la clave de desarrollo. Solo lo invoca <c>/connect/token</c>.
/// </summary>
internal sealed class TokenIssuer(
    SigningKeys keys,
    MockStore store,
    TimeProvider timeProvider,
    IOptions<MockOptions> options,
    ILogger<TokenIssuer> logger)
{
    public const string WrongAudience = "unknown-api";

    private readonly JsonWebTokenHandler handler = new() { SetDefaultTimesOnTokenCreation = false };
    private readonly MockOptions settings = options.Value;

    public IssuedTokens Issue(MockPersona persona, MockSession session, string clientId, IReadOnlyList<string> scopes, string nonce, string refreshFamilyId)
    {
        var now = timeProvider.GetUtcNow();
        var lifetime = settings.Lifetimes.AccessToken;
        var accessTokenId = MockStore.NewId("at_");

        var issuedAt = now;
        IReadOnlyList<string> audiences = settings.Audiences;
        if (persona.TokenVariant == TokenVariant.Expired)
        {
            // Caducado fuera de la tolerancia de reloj.
            issuedAt = now - lifetime - settings.Lifetimes.ClockSkew - TimeSpan.FromMinutes(1);
        }
        else if (persona.TokenVariant == TokenVariant.WrongAudience)
        {
            audiences = [WrongAudience];
        }

        var accessClaims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [JwtRegisteredClaimNames.Aud] = audiences.ToArray(),
            [JwtRegisteredClaimNames.Sub] = persona.UserId,
            [JwtRegisteredClaimNames.Jti] = accessTokenId,
            [G1ClaimTypes.ClientId] = clientId,
            [G1ClaimTypes.Scope] = string.Join(' ', scopes),
            [G1ClaimTypes.SessionId] = session.SessionId,
            [G1ClaimTypes.Name] = persona.DisplayName,
            [G1ClaimTypes.Roles] = persona.Roles.ToArray(),
            [G1ClaimTypes.Permissions] = persona.Permissions.ToArray(),
            [G1ClaimTypes.EmailVerified] = persona.EmailVerified,
            [G1ClaimTypes.PhoneVerified] = persona.PhoneVerified,
        };

        var accessToken = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Claims = accessClaims,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = (issuedAt + lifetime).UtcDateTime,
            SigningCredentials = keys.SigningCredentials,
            TokenType = "at+jwt",
        });

        if (persona.TokenVariant == TokenVariant.InvalidSignature)
        {
            accessToken = CorruptSignature(accessToken);
        }

        string? idToken = null;
        if (scopes.Contains(G1Scopes.OpenId))
        {
            var idClaims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [JwtRegisteredClaimNames.Aud] = clientId,
                [JwtRegisteredClaimNames.Sub] = persona.UserId,
                [JwtRegisteredClaimNames.AuthTime] = session.CreatedAt.ToUnixTimeSeconds(),
                [JwtRegisteredClaimNames.Nonce] = nonce,
                [JwtRegisteredClaimNames.Amr] = MockPersona.AuthenticationMethods.ToArray(),
                [G1ClaimTypes.SessionId] = session.SessionId,
            };

            if (scopes.Contains(G1Scopes.Profile))
            {
                idClaims[G1ClaimTypes.Name] = persona.DisplayName;
            }

            if (scopes.Contains(G1Scopes.Email))
            {
                idClaims[G1ClaimTypes.Email] = persona.Email;
                idClaims[G1ClaimTypes.EmailVerified] = persona.EmailVerified;
            }

            idToken = handler.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = settings.Issuer,
                Claims = idClaims,
                IssuedAt = now.UtcDateTime,
                NotBefore = now.UtcDateTime,
                Expires = (now + settings.Lifetimes.IdToken).UtcDateTime,
                SigningCredentials = keys.SigningCredentials,
            });
        }

        string? refreshToken = null;
        if (scopes.Contains(G1Scopes.OfflineAccess))
        {
            refreshToken = store.IssueRefreshToken(refreshFamilyId, session.SessionId, persona.UserId, clientId, scopes, nonce).Token;
        }

        if (persona.TokenVariant == TokenVariant.Revoked)
        {
            // Revocación simulada: la sesión y el access token quedan revocados en G1.
            store.RevokeAccessToken(accessTokenId);
            store.RevokeSession(session.SessionId, "admin_revoked");
        }

        logger.LogInformation(
            "Auditoría: tokens emitidos para {UserId} en la sesión {SessionId} (cliente {ClientId}).",
            persona.UserId, session.SessionId, clientId);

        return new IssuedTokens(accessToken, idToken, refreshToken, (int)lifetime.TotalSeconds, string.Join(' ', scopes));
    }

    /// <summary>Valida un JWT emitido por el mock ignorando su caducidad (para <c>id_token_hint</c> y revocación).</summary>
    public async Task<JsonWebToken?> ReadOwnTokenAsync(string token)
    {
        var result = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = settings.Issuer,
            ValidateAudience = false,
            ValidateLifetime = false,
            IssuerSigningKey = keys.ValidationKey,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
        }).ConfigureAwait(false);

        return result.IsValid ? result.SecurityToken as JsonWebToken : null;
    }

    private static string CorruptSignature(string token)
    {
        var lastDot = token.LastIndexOf('.');
        var signature = token[(lastDot + 1)..].ToCharArray();
        signature[0] = signature[0] == 'A' ? 'B' : 'A';
        signature[^2] = signature[^2] == 'A' ? 'B' : 'A';
        return string.Concat(token.AsSpan(0, lastDot + 1), new string(signature));
    }
}
