using G1.Identity.Client;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace G1.Identity.Mock.Security;

internal sealed record IssuedTokens(string AccessToken, string? IdToken, int ExpiresIn, string Scope);

/// <summary>
/// Emite access e ID tokens RS256 firmados con la clave de desarrollo. Cada access token tiene una sola audiencia,
/// la del scope de recurso pedido, y solo los permisos de esa audiencia (acuerdo G1 v1.1).
/// </summary>
internal sealed class TokenIssuer(
    SigningKeys keys,
    MockStore store,
    TimeProvider timeProvider,
    IOptions<MockOptions> options,
    ILogger<TokenIssuer> logger)
{
    public const string WrongAudience = "unknown-api";

    private static readonly Dictionary<string, string> PermissionPrefixes = new(StringComparer.Ordinal)
    {
        [G1Audiences.IdentityApi] = "identity.",
        [G1Audiences.DeportivaApi] = "deportiva.",
        [G1Audiences.SociosApi] = "socios.",
        [G1Audiences.G4Api] = "g4.",
    };

    private readonly JsonWebTokenHandler handler = new() { SetDefaultTimesOnTokenCreation = false };
    private readonly MockOptions settings = options.Value;

    /// <summary>Audiencia del access token: la del único scope de recurso o, sin él, el propio cliente (solo sirve para userinfo).</summary>
    public static string AudienceFor(IEnumerable<string> scopes, string clientId) =>
        scopes.Select(scope => G1Scopes.ResourceAudiences.GetValueOrDefault(scope)).FirstOrDefault(audience => audience is not null) ?? clientId;

    public static IReadOnlyList<string> FilterPermissions(IEnumerable<string> permissions, string audience) =>
        PermissionPrefixes.TryGetValue(audience, out var prefix)
            ? permissions.Where(permission => permission.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList()
            : [];

    public IssuedTokens IssueForUser(MockPersona persona, MockSession session, string clientId, IReadOnlyList<string> scopes, string nonce)
    {
        var now = timeProvider.GetUtcNow();
        var lifetime = settings.Lifetimes.AccessToken;
        var accessTokenId = MockStore.NewId("at_");

        var issuedAt = now;
        var audience = AudienceFor(scopes, clientId);
        if (persona.TokenVariant == TokenVariant.Expired)
        {
            // Caducado fuera de la tolerancia de reloj.
            issuedAt = now - lifetime - settings.Lifetimes.ClockSkew - TimeSpan.FromMinutes(1);
        }
        else if (persona.TokenVariant == TokenVariant.WrongAudience)
        {
            audience = WrongAudience;
        }

        var accessClaims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [JwtRegisteredClaimNames.Aud] = audience,
            [JwtRegisteredClaimNames.Sub] = persona.UserId,
            [JwtRegisteredClaimNames.Jti] = accessTokenId,
            [G1ClaimTypes.ClientId] = clientId,
            [G1ClaimTypes.Scope] = string.Join(' ', scopes),
            [G1ClaimTypes.SessionId] = session.SessionId,
            [G1ClaimTypes.Name] = persona.DisplayName,
            [G1ClaimTypes.Roles] = persona.Roles.ToArray(),
            [G1ClaimTypes.Permissions] = FilterPermissions(persona.Permissions, audience).ToArray(),
            [G1ClaimTypes.EmailVerified] = persona.EmailVerified,
            [G1ClaimTypes.PhoneVerified] = persona.PhoneVerified,
        };

        var accessToken = CreateAccessToken(accessClaims, issuedAt, lifetime);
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
                idClaims[G1ClaimTypes.Roles] = persona.Roles.ToArray();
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

        if (persona.TokenVariant == TokenVariant.Revoked)
        {
            // Revocación simulada: la sesión y el access token quedan revocados en G1.
            store.RevokeAccessToken(accessTokenId);
            store.RevokeSession(session.SessionId, "admin_revoked");
        }

        logger.LogInformation(
            "Auditoría: token de usuario emitido para {UserId} (sesión {SessionId}, cliente {ClientId}, audiencia {Audience}).",
            persona.UserId, session.SessionId, clientId, audience);

        return new IssuedTokens(accessToken, idToken, (int)lifetime.TotalSeconds, string.Join(' ', scopes));
    }

    /// <summary>Token de servicio (Client Credentials): <c>sub</c> es el cliente y no representa a una persona.</summary>
    public IssuedTokens IssueForService(MockClientOptions client, string scope)
    {
        var now = timeProvider.GetUtcNow();
        var lifetime = settings.Lifetimes.AccessToken;
        var audience = G1Scopes.ResourceAudiences[scope];

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [JwtRegisteredClaimNames.Aud] = audience,
            [JwtRegisteredClaimNames.Sub] = client.ClientId,
            [JwtRegisteredClaimNames.Jti] = MockStore.NewId("at_"),
            [G1ClaimTypes.ClientId] = client.ClientId,
            [G1ClaimTypes.Scope] = scope,
            [G1ClaimTypes.Permissions] = FilterPermissions(client.Permissions, audience).ToArray(),
        };

        logger.LogInformation("Auditoría: token de servicio emitido para {ClientId} (audiencia {Audience}).", client.ClientId, audience);
        return new IssuedTokens(CreateAccessToken(claims, now, lifetime), null, (int)lifetime.TotalSeconds, scope);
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

    private string CreateAccessToken(Dictionary<string, object> claims, DateTimeOffset issuedAt, TimeSpan lifetime) =>
        handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Claims = claims,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = (issuedAt + lifetime).UtcDateTime,
            SigningCredentials = keys.SigningCredentials,
            TokenType = "at+jwt",
        });

    private static string CorruptSignature(string token)
    {
        var lastDot = token.LastIndexOf('.');
        var signature = token[(lastDot + 1)..].ToCharArray();
        signature[0] = signature[0] == 'A' ? 'B' : 'A';
        signature[^2] = signature[^2] == 'A' ? 'B' : 'A';
        return string.Concat(token.AsSpan(0, lastDot + 1), new string(signature));
    }
}
