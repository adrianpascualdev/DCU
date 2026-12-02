using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using G1.Identity.Client;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Security;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace G1.Identity.Mock.Endpoints;

/// <summary>
/// Superficie OIDC/OAuth del mock: solo Authorization Code + PKCE S256 y refresh rotativo.
/// </summary>
internal static partial class OidcEndpoints
{
    private static readonly string[] SupportedScopes =
        [G1Scopes.OpenId, G1Scopes.Profile, G1Scopes.Email, G1Scopes.OfflineAccess, G1Scopes.IdentityApi];

    public static void MapOidcEndpoints(this IEndpointRouteBuilder app)
    {
        var oidc = app.MapGroup(string.Empty).WithTags("OIDC");

        oidc.MapGet("/.well-known/openid-configuration", GetDiscovery);
        oidc.MapGet("/.well-known/jwks.json", (SigningKeys keys) => Results.Json(keys.ToJwks()));
        oidc.MapGet("/connect/authorize", AuthorizeAsync);
        oidc.MapPost("/connect/token", ExchangeTokenAsync).DisableAntiforgery();
        oidc.MapGet("/connect/userinfo", GetUserInfo).RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes(MockAuthentication.BearerScheme).RequireAuthenticatedUser());
        oidc.MapPost("/connect/revoke", RevokeAsync).DisableAntiforgery();
        oidc.MapGet("/connect/logout", context => LogoutAsync(context, context.Request.Query));
        oidc.MapPost("/connect/logout", async context =>
        {
            var form = context.Request.HasFormContentType ? await context.Request.ReadFormAsync() : FormCollection.Empty;
            await LogoutAsync(context, form);
        }).DisableAntiforgery();
    }

    private static IResult GetDiscovery(IOptions<MockOptions> options)
    {
        var issuer = options.Value.Issuer.TrimEnd('/');
        return Results.Json(new
        {
            issuer,
            authorization_endpoint = $"{issuer}/connect/authorize",
            token_endpoint = $"{issuer}/connect/token",
            userinfo_endpoint = $"{issuer}/connect/userinfo",
            jwks_uri = $"{issuer}/.well-known/jwks.json",
            revocation_endpoint = $"{issuer}/connect/revoke",
            end_session_endpoint = $"{issuer}/connect/logout",
            response_types_supported = new[] { "code" },
            response_modes_supported = new[] { "query" },
            grant_types_supported = new[] { "authorization_code", "refresh_token" },
            code_challenge_methods_supported = new[] { "S256" },
            scopes_supported = SupportedScopes,
            token_endpoint_auth_methods_supported = new[] { "none" },
            subject_types_supported = new[] { "public" },
            id_token_signing_alg_values_supported = new[] { "RS256" },
            claims_supported = new[]
            {
                "sub", "name", "email", "email_verified", "phone_verified", "sid", "roles", "permissions", "auth_time", "nonce", "amr",
            },
        });
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext context, IOptions<MockOptions> options, IHostEnvironment environment, MockStore store)
    {
        var query = context.Request.Query;
        context.Response.Headers.CacheControl = "no-store";

        // Sin cliente o URI de redirección válidos no se redirige nunca (RFC 6749, 4.1.2.1).
        var client = FindClient(options.Value, query["client_id"]);
        if (client is null)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_client", "El cliente no está registrado.");
        }

        string redirectUri = query["redirect_uri"].ToString();
        if (!client.RedirectUris.Contains(redirectUri, StringComparer.Ordinal))
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "La URI de redirección no está registrada.");
        }

        string state = query["state"].ToString();
        if (state.Length < 8)
        {
            return RedirectError(redirectUri, null, "invalid_request", "El parámetro state es obligatorio (mínimo 8 caracteres).");
        }

        if (query["response_type"] != "code")
        {
            return RedirectError(redirectUri, state, "invalid_request", "Solo se admite response_type=code.");
        }

        var scopes = query["scope"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (!scopes.Contains(G1Scopes.OpenId) || scopes.Any(scope => !SupportedScopes.Contains(scope)))
        {
            return RedirectError(redirectUri, state, "invalid_scope", "Los scopes no son válidos; openid es obligatorio.");
        }

        string nonce = query["nonce"].ToString();
        if (nonce.Length < 8)
        {
            return RedirectError(redirectUri, state, "invalid_request", "El parámetro nonce es obligatorio (mínimo 8 caracteres).");
        }

        if (query["code_challenge_method"] != "S256")
        {
            return RedirectError(redirectUri, state, "invalid_request", "PKCE es obligatorio y solo se admite code_challenge_method=S256.");
        }

        string codeChallenge = query["code_challenge"].ToString();
        if (!PkceValueRegex().IsMatch(codeChallenge))
        {
            return RedirectError(redirectUri, state, "invalid_request", "El code_challenge no es válido.");
        }

        var isDevelopment = environment.IsDevelopmentOrTesting();
        string? personaKey = query["mock_persona"];
        string? userId;
        string? sessionId;

        if (isDevelopment && !string.IsNullOrEmpty(personaKey))
        {
            var persona = Personas.FindByKey(personaKey);
            if (persona is null || !persona.CanAuthenticate)
            {
                return RedirectError(redirectUri, state, "access_denied", "No se ha podido iniciar sesión.");
            }

            var session = await PersonaSignIn.SignInAsync(context, persona, client.ClientId);
            userId = persona.UserId;
            sessionId = session.SessionId;
        }
        else
        {
            var cookie = await context.AuthenticateAsync(MockAuthentication.CookieScheme);
            userId = cookie.Principal?.GetG1UserId();
            sessionId = cookie.Principal?.GetG1SessionId();

            if (!cookie.Succeeded || userId is null || sessionId is null)
            {
                if (!isDevelopment)
                {
                    return RedirectError(redirectUri, state, "access_denied", "No se ha podido iniciar sesión.");
                }

                var returnUrl = context.Request.Path + context.Request.QueryString;
                return Results.Redirect("/mock/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
            }
        }

        var code = MockStore.NewId("ac_", 32);
        store.AddCode(new AuthorizationCode(
            code, client.ClientId, redirectUri, codeChallenge, scopes, nonce, sessionId, userId,
            context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow() + options.Value.Lifetimes.AuthorizationCode));

        return Results.Redirect(QueryHelpers.AddQueryString(redirectUri, new Dictionary<string, string?>
        {
            ["code"] = code,
            ["state"] = state,
            ["iss"] = options.Value.Issuer.TrimEnd('/'),
        }));
    }

    private static async Task<IResult> ExchangeTokenAsync(HttpContext context, IOptions<MockOptions> options, MockStore store, TokenIssuer issuer)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";

        if (!context.Request.HasFormContentType)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "El cuerpo debe ser application/x-www-form-urlencoded.");
        }

        var form = await context.Request.ReadFormAsync();
        string grantType = form["grant_type"].ToString();
        if (string.IsNullOrEmpty(grantType))
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "Falta grant_type.");
        }

        if (grantType is not ("authorization_code" or "refresh_token"))
        {
            return OAuthError(StatusCodes.Status400BadRequest, "unsupported_grant_type", "Solo se admiten authorization_code y refresh_token.");
        }

        var client = FindClient(options.Value, form["client_id"]);
        if (client is null)
        {
            return OAuthError(StatusCodes.Status401Unauthorized, "invalid_client", "El cliente no es válido.");
        }

        return grantType == "authorization_code"
            ? ExchangeCode(form, client, store, issuer)
            : ExchangeRefreshToken(form, client, store, issuer);
    }

    private static IResult ExchangeCode(IFormCollection form, MockClientOptions client, MockStore store, TokenIssuer issuer)
    {
        string code = form["code"].ToString();
        string redirectUri = form["redirect_uri"].ToString();
        string verifier = form["code_verifier"].ToString();

        if (code.Length == 0 || redirectUri.Length == 0 || verifier.Length == 0)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "Faltan code, redirect_uri o code_verifier.");
        }

        if (!PkceValueRegex().IsMatch(verifier))
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "El code_verifier no es válido.");
        }

        var entry = store.RedeemCode(code);
        if (entry is null
            || entry.ClientId != client.ClientId
            || entry.RedirectUri != redirectUri
            || !FixedTimeEquals(ComputeS256(verifier), entry.CodeChallenge))
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "El código no es válido o ya se ha usado.");
        }

        var persona = Personas.FindByUserId(entry.UserId);
        var session = store.TouchActiveSession(entry.SessionId, entry.UserId);
        if (persona is null || !persona.CanAuthenticate || session is null)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "La sesión ya no es válida.");
        }

        var tokens = issuer.Issue(persona, session, client.ClientId, entry.Scopes, entry.Nonce, MockStore.NewId("fam_"));
        return TokenResponse(tokens);
    }

    private static IResult ExchangeRefreshToken(IFormCollection form, MockClientOptions client, MockStore store, TokenIssuer issuer)
    {
        string refreshToken = form["refresh_token"].ToString();
        if (refreshToken.Length == 0)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "Falta refresh_token.");
        }

        var entry = store.ConsumeRefreshToken(refreshToken, client.ClientId);
        if (entry is null)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "El refresh token no es válido.");
        }

        var scopes = entry.Scopes;
        string requested = form["scope"].ToString();
        if (requested.Length > 0)
        {
            var requestedScopes = requested.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
            if (requestedScopes.Any(scope => !entry.Scopes.Contains(scope)))
            {
                return OAuthError(StatusCodes.Status400BadRequest, "invalid_scope", "No se pueden ampliar los scopes al refrescar.");
            }

            scopes = requestedScopes;
        }

        var persona = Personas.FindByUserId(entry.UserId);
        var session = store.TouchActiveSession(entry.SessionId, entry.UserId);
        if (persona is null || !persona.CanAuthenticate || session is null)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "La sesión ya no es válida.");
        }

        var tokens = issuer.Issue(persona, session, client.ClientId, scopes, entry.Nonce, entry.FamilyId);
        return TokenResponse(tokens);
    }

    private static IResult GetUserInfo(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";

        var persona = Personas.FindByUserId(context.User.GetG1UserId());
        if (persona is null)
        {
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var scopes = (context.User.FindFirst(G1ClaimTypes.Scope)?.Value ?? string.Empty).Split(' ');
        var claims = new Dictionary<string, object> { ["sub"] = persona.UserId };

        if (scopes.Contains(G1Scopes.Profile))
        {
            claims["name"] = persona.DisplayName;
        }

        if (scopes.Contains(G1Scopes.Email))
        {
            claims["email"] = persona.Email;
            claims["email_verified"] = persona.EmailVerified;
        }

        return Results.Json(claims);
    }

    private static async Task<IResult> RevokeAsync(HttpContext context, IOptions<MockOptions> options, MockStore store, TokenIssuer issuer)
    {
        if (!context.Request.HasFormContentType)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "El cuerpo debe ser application/x-www-form-urlencoded.");
        }

        var form = await context.Request.ReadFormAsync();
        var client = FindClient(options.Value, form["client_id"]);
        if (client is null)
        {
            return OAuthError(StatusCodes.Status401Unauthorized, "invalid_client", "El cliente no es válido.");
        }

        string token = form["token"].ToString();
        if (token.Length == 0)
        {
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "Falta token.");
        }

        if (token.Count(character => character == '.') == 2)
        {
            var jwt = await issuer.ReadOwnTokenAsync(token);
            if (jwt is not null
                && jwt.TryGetPayloadValue<string>(G1ClaimTypes.ClientId, out var tokenClient)
                && tokenClient == client.ClientId
                && jwt.TryGetPayloadValue<string>(JwtRegisteredClaimNames.Jti, out var tokenId))
            {
                store.RevokeAccessToken(tokenId);
            }
        }
        else
        {
            store.RevokeRefreshToken(token, client.ClientId);
        }

        // RFC 7009: misma respuesta aunque el token no exista o ya estuviera revocado.
        return Results.Ok();
    }

    private static async Task LogoutAsync(HttpContext context, IEnumerable<KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>> parameters)
    {
        var values = parameters.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        var options = context.RequestServices.GetRequiredService<IOptions<MockOptions>>().Value;
        var store = context.RequestServices.GetRequiredService<MockStore>();
        var issuer = context.RequestServices.GetRequiredService<TokenIssuer>();

        string? sessionId = null;
        string? clientId = values.GetValueOrDefault("client_id");

        if (values.GetValueOrDefault("id_token_hint") is { Length: > 0 } idTokenHint)
        {
            var idToken = await issuer.ReadOwnTokenAsync(idTokenHint);
            if (idToken is null)
            {
                await WriteOAuthErrorAsync(context, "invalid_request", "El id_token_hint no es válido.");
                return;
            }

            idToken.TryGetPayloadValue<string>(G1ClaimTypes.SessionId, out sessionId);
            clientId ??= idToken.Audiences.FirstOrDefault();
        }

        var cookie = await context.AuthenticateAsync(MockAuthentication.CookieScheme);
        sessionId ??= cookie.Principal?.GetG1SessionId();

        string? postLogoutRedirectUri = values.GetValueOrDefault("post_logout_redirect_uri");
        if (!string.IsNullOrEmpty(postLogoutRedirectUri))
        {
            var client = FindClient(options, clientId);
            if (client is null || !client.PostLogoutRedirectUris.Contains(postLogoutRedirectUri, StringComparer.Ordinal))
            {
                await WriteOAuthErrorAsync(context, "invalid_request", "La URI de retorno no está registrada para el cliente.");
                return;
            }
        }

        if (sessionId is not null)
        {
            store.RevokeSession(sessionId, "logout");
        }

        await context.SignOutAsync(MockAuthentication.CookieScheme);

        if (string.IsNullOrEmpty(postLogoutRedirectUri))
        {
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        var target = values.GetValueOrDefault("state") is { Length: > 0 } state
            ? QueryHelpers.AddQueryString(postLogoutRedirectUri, "state", state)
            : postLogoutRedirectUri;

        context.Response.Redirect(target);
    }

    private static MockClientOptions? FindClient(MockOptions options, string? clientId) =>
        string.IsNullOrEmpty(clientId)
            ? null
            : options.Clients.FirstOrDefault(client => string.Equals(client.ClientId, clientId, StringComparison.Ordinal));

    private static IResult TokenResponse(IssuedTokens tokens)
    {
        var body = new Dictionary<string, object>
        {
            ["access_token"] = tokens.AccessToken,
            ["token_type"] = "Bearer",
            ["expires_in"] = tokens.ExpiresIn,
            ["scope"] = tokens.Scope,
        };

        if (tokens.IdToken is not null)
        {
            body["id_token"] = tokens.IdToken;
        }

        if (tokens.RefreshToken is not null)
        {
            body["refresh_token"] = tokens.RefreshToken;
        }

        return Results.Json(body);
    }

    private static IResult OAuthError(int status, string error, string description) =>
        Results.Json(new { error, error_description = description }, statusCode: status);

    private static Task WriteOAuthErrorAsync(HttpContext context, string error, string description)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return context.Response.WriteAsJsonAsync(new { error, error_description = description });
    }

    private static IResult RedirectError(string redirectUri, string? state, string error, string description)
    {
        var parameters = new Dictionary<string, string?> { ["error"] = error, ["error_description"] = description };
        if (!string.IsNullOrEmpty(state))
        {
            parameters["state"] = state;
        }

        return Results.Redirect(QueryHelpers.AddQueryString(redirectUri, parameters));
    }

    private static string ComputeS256(string verifier) => MockStore.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static bool FixedTimeEquals(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(left), Encoding.ASCII.GetBytes(right));

    /// <summary>Valores PKCE válidos (RFC 7636): 43 a 128 caracteres no reservados.</summary>
    [GeneratedRegex("^[A-Za-z0-9._~-]{43,128}$")]
    private static partial Regex PkceValueRegex();
}

internal static class HostEnvironmentExtensions
{
    public const string TestingEnvironment = "Testing";

    public static bool IsDevelopmentOrTesting(this IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment(TestingEnvironment);
}
