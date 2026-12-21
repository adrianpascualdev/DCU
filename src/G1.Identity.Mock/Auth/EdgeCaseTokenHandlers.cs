using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Valida la activación de escenarios de tokens limitada a clientes de prueba.
    /// </summary>
    internal sealed class ValidateEdgeCaseTokenScenarioHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenRequestContext>
    {
        private readonly EdgeCaseTokenScenario _scenario;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _configuration;

        public ValidateEdgeCaseTokenScenarioHandler(
            EdgeCaseTokenScenario scenario,
            IWebHostEnvironment environment,
            IConfiguration configuration)
        {
            _scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
            _environment = environment ?? throw new ArgumentNullException(nameof(environment));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        public ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenRequestContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            var parameter = context.Request.GetParameter(EdgeCaseTokens.ParameterName);
            var value = parameter.ToString();
            if (string.IsNullOrWhiteSpace(value))
            {
                return default;
            }

            if (!_environment.IsDevelopment() && !_environment.IsEnvironment(Constants.Environments.Testing))
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest, "El escenario de token no está disponible en este entorno.", null);
                return default;
            }

            if (!context.Request.IsAuthorizationCodeGrantType())
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest, "El escenario de token solo admite authorization_code.", null);
                return default;
            }

            var allowedClients = _configuration.GetSection("Identity:Testing:EdgeCaseTokenClients").Get<string[]>() ?? [];
            if (string.IsNullOrWhiteSpace(context.Request.ClientId)
                || !allowedClients.Contains(context.Request.ClientId, StringComparer.Ordinal))
            {
                context.Reject(OpenIddictConstants.Errors.UnauthorizedClient, "El cliente no puede solicitar escenarios de token.", null);
                return default;
            }

            if (value is not EdgeCaseTokens.Expired
                and not EdgeCaseTokens.Revoked
                and not EdgeCaseTokens.WrongAudience
                and not EdgeCaseTokens.InvalidSignature)
            {
                context.Reject(OpenIddictConstants.Errors.InvalidRequest, "El escenario de token no es válido.", null);
                return default;
            }

            _scenario.Value = value;
            return default;
        }
    }

    /// <summary>
    /// Ajusta exclusivamente el principal del access token después de su preparación.
    /// </summary>
    internal sealed class PrepareEdgeCaseAccessTokenHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        private readonly EdgeCaseTokenScenario _scenario;
        private readonly TimeProvider _timeProvider;

        public PrepareEdgeCaseAccessTokenHandler(EdgeCaseTokenScenario scenario, TimeProvider timeProvider)
        {
            _scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        }

        public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.AccessTokenPrincipal is null)
            {
                return default;
            }

            if (string.Equals(_scenario.Value, EdgeCaseTokens.Expired, StringComparison.Ordinal))
            {
                var expiredAt = _timeProvider.GetUtcNow().AddMinutes(-3).UtcDateTime;
                context.AccessTokenPrincipal.SetExpirationDate(expiredAt);
            }
            else if (string.Equals(_scenario.Value, EdgeCaseTokens.WrongAudience, StringComparison.Ordinal))
            {
                context.AccessTokenPrincipal.SetAudiences(EdgeCaseTokens.WrongAudienceValue);
                context.AccessTokenPrincipal.SetClaims(Constants.Claims.Permissions, []);
            }

            return default;
        }
    }

    /// <summary>
    /// Altera exclusivamente la firma del access token ya emitido para probar validación JWKS.
    /// </summary>
    internal sealed class CorruptEdgeCaseAccessTokenSignatureHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        private readonly EdgeCaseTokenScenario _scenario;

        public CorruptEdgeCaseAccessTokenSignatureHandler(EdgeCaseTokenScenario scenario)
        {
            _scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
        }

        public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (!string.Equals(_scenario.Value, EdgeCaseTokens.InvalidSignature, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(context.AccessToken))
            {
                return default;
            }

            var parts = context.AccessToken.Split('.');
            if (parts.Length != 3)
            {
                context.Reject(OpenIddictConstants.Errors.ServerError, "No se pudo alterar la firma del token de prueba.", null);
                return default;
            }

            var signature = WebEncoders.Base64UrlDecode(parts[2]);
            if (signature.Length == 0)
            {
                context.Reject(OpenIddictConstants.Errors.ServerError, "No se pudo alterar la firma del token de prueba.", null);
                return default;
            }

            signature[0] ^= 0x01;
            context.AccessToken = string.Concat(parts[0], ".", parts[1], ".", WebEncoders.Base64UrlEncode(signature));
            return default;
        }
    }

    /// <summary>
    /// Revoca únicamente la entrada persistida del access token de prueba después de emitir el JWT.
    /// </summary>
    internal sealed class RevokeEdgeCaseAccessTokenHandler
        : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        private readonly EdgeCaseTokenScenario _scenario;
        private readonly IOpenIddictTokenManager _tokens;

        public RevokeEdgeCaseAccessTokenHandler(
            EdgeCaseTokenScenario scenario,
            IOpenIddictTokenManager tokens)
        {
            _scenario = scenario ?? throw new ArgumentNullException(nameof(scenario));
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        }

        public async ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (!string.Equals(_scenario.Value, EdgeCaseTokens.Revoked, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(context.AccessToken))
            {
                return;
            }

            var tokenId = context.AccessTokenPrincipal?.GetTokenId();
            if (string.IsNullOrWhiteSpace(tokenId))
            {
                context.Reject(OpenIddictConstants.Errors.ServerError, "No se pudo revocar el token de prueba.", null);
                return;
            }

            var token = await _tokens.FindByIdAsync(tokenId).ConfigureAwait(false);
            if (token is null
                || !await _tokens.TryRevokeAsync(token).ConfigureAwait(false)
                || !string.Equals(
                    await _tokens.GetStatusAsync(token).ConfigureAwait(false),
                    OpenIddictConstants.Statuses.Revoked,
                    StringComparison.Ordinal))
            {
                context.Reject(OpenIddictConstants.Errors.ServerError, "No se pudo revocar el token de prueba.", null);
            }
        }
    }
}
