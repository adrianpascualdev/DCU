using G1.Identity.Mock.Abstractions;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Vincula los refresh tokens persistidos por OpenIddict con la sesión del mock antes de enviar la respuesta.
    /// </summary>
    internal sealed class RefreshTokenSessionHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        private readonly ISessionService _sessions;
        private readonly IOpenIddictTokenManager _tokens;

        /// <summary>
        /// Inicializa el handler de ciclo de vida de refresh tokens.
        /// </summary>
        public RefreshTokenSessionHandler(ISessionService sessions, IOpenIddictTokenManager tokens)
        {
            _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
            _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        }

        /// <inheritdoc />
        public async ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            ArgumentNullException.ThrowIfNull(context);

            var refreshTokenPrincipal = context.RefreshTokenPrincipal;
            if (!context.EndpointType.HasFlag(OpenIddictServerEndpointType.Token)
                || !context.IncludeRefreshToken
                || refreshTokenPrincipal is null)
            {
                return;
            }

            var sessionId = refreshTokenPrincipal.FindFirst(Constants.Claims.SessionId)?.Value;
            var nextTokenId = refreshTokenPrincipal.GetTokenId();
            if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(nextTokenId))
            {
                context.Reject(OpenIddictConstants.Errors.ServerError, "No se pudo vincular el refresh token a la sesión.", null);
                return;
            }

            var nextToken = await _tokens.FindByIdAsync(nextTokenId).ConfigureAwait(false);
            if (nextToken is null)
            {
                context.Reject(OpenIddictConstants.Errors.ServerError, "No se pudo persistir el refresh token.", null);
                return;
            }

            var previousTokenId = context.Request.IsRefreshTokenGrantType()
                ? context.Principal?.GetTokenId()
                : null;
            var linked = context.Request.IsAuthorizationCodeGrantType()
                ? _sessions.LinkRefreshToken(sessionId, nextTokenId)
                : !string.IsNullOrWhiteSpace(previousTokenId)
                    && _sessions.IsRefreshTokenActive(sessionId, previousTokenId)
                    && _sessions.RotateRefreshToken(sessionId, previousTokenId, nextTokenId);

            if (linked)
            {
                return;
            }

            await _tokens.TryRevokeAsync(nextToken).ConfigureAwait(false);
            context.Reject(OpenIddictConstants.Errors.InvalidGrant, "El refresh token no se pudo vincular a una sesión activa.", null);
        }
    }
}
