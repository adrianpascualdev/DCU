using G1.Identity.Mock;
using G1.Identity.Mock.Auth;
using G1.Identity.Mock.Hosting;
using G1.Identity.Mock.Settings;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>
    /// Configura los componentes independientes de OpenIddict para el mock de identidad.
    /// </summary>
    public static class OpenIddictConfiguration
    {
        /// <summary>
        /// Registra el servidor OpenIddict con el flujo y los valores temporales aprobados para la fase A.
        /// </summary>
        /// <param name="services">ColecciÃ³n de servicios de la aplicaciÃ³n.</param>
        /// <param name="options">Opciones de identidad previamente validadas.</param>
        /// <param name="additionalScopes">
        /// Scopes de API de los clientes intergrupales que el servidor debe reconocer.
        /// </param>
        /// <returns>La colecciÃ³n de servicios configurada.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="services"/> u <paramref name="options"/> son nulos.
        /// </exception>
        public static IServiceCollection ConfigureOpenIddict(
            this IServiceCollection services,
            MockOptions options,
            IEnumerable<string>? additionalScopes = null,
            DeploymentOptions? deployment = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(options);
            var integrationScopes = additionalScopes?.ToArray() ?? [];
            services.AddHttpContextAccessor();
            services.AddScoped<EdgeCaseTokenScenario>();

            services.AddOpenIddict()
                .AddServer(server => server
                    .SetAuthorizationEndpointUris("/connect/authorize")
                    .SetTokenEndpointUris("/connect/token")
                    .SetUserInfoEndpointUris("/connect/userinfo")
                    .SetRevocationEndpointUris("/connect/revoke")
                    .SetEndSessionEndpointUris("/connect/logout")
                    .SetJsonWebKeySetEndpointUris("/.well-known/jwks.json")
                    .AllowAuthorizationCodeFlow()
                     .AllowRefreshTokenFlow()
                     .AllowClientCredentialsFlow()
                     .RequireProofKeyForCodeExchange()
                     .EnableAuthorizationRequestCaching()
                     .EnableEndSessionRequestCaching()
.AddEventHandler(
    OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessAuthenticationContext>()
        .UseScopedHandler<RejectInvalidLogoutHintHandler>()
        .SetOrder(OpenIddictServerHandlers.EvaluateValidatedTokens.Descriptor.Order + 500)
        .Build())
.AddEventHandler(
    OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateEndSessionRequestContext>()
        .UseScopedHandler<RequireLogoutSubjectHandler>()
        .SetOrder(OpenIddictServerHandlers.Session.ValidateRequestUriParameter.Descriptor.Order - 500)
        .Build())
.AddEventHandler(
    OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateEndSessionRequestContext>()
        .UseScopedHandler<CaptureLogoutHintSubjectHandler>()
        .SetOrder(OpenIddictServerHandlers.Session.ValidateAuthentication.Descriptor.Order + 500)
        .Build())
                     .AddEventHandler(
                         OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractEndSessionRequestContext>()
                             .UseScopedHandler<RestoreLogoutConfirmationRequestHandler>()
                             .SetOrder(OpenIddictServerHandlers.Session.ExtractEndSessionRequest.Descriptor.Order + 500)
                             .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
                            .UseScopedHandler<RefreshTokenSessionHandler>()
                            .SetOrder(OpenIddictServerHandlers.GenerateIdentityToken.Descriptor.Order + 500)
                            .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateTokenRequestContext>()
                            .UseScopedHandler<ValidateEdgeCaseTokenScenarioHandler>()
                            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateGrantType.Descriptor.Order + 500)
                            .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
                            .UseScopedHandler<ValidateIntegrationAuthorizationScopesHandler>()
                            .SetOrder(OpenIddictServerHandlers.Authentication.ValidateGrantTypePermissions.Descriptor.Order - 500)
                            .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateTokenRequestContext>()
                            .UseScopedHandler<ValidateIntegrationTokenScopesHandler>()
                            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateScopePermissions.Descriptor.Order + 500)
                            .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
                            .UseSingletonHandler<RolesClaimHandler>()
                            .SetOrder(OpenIddictServerHandlers.PrepareIdentityTokenPrincipal.Descriptor.Order + 500)
                            .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
                            .UseScopedHandler<PrepareEdgeCaseAccessTokenHandler>()
                            .SetOrder(OpenIddictServerHandlers.PrepareAccessTokenPrincipal.Descriptor.Order + 500)
                            .Build())
                     .AddEventHandler(
                         OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
                             .UseScopedHandler<CorruptEdgeCaseAccessTokenSignatureHandler>()
                             .SetOrder(OpenIddictServerHandlers.GenerateAccessToken.Descriptor.Order + 500)
                             .Build())
                     .AddEventHandler(
                         OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
                             .UseScopedHandler<RevokeEdgeCaseAccessTokenHandler>()
                             .SetOrder(OpenIddictServerHandlers.GenerateAccessToken.Descriptor.Order + 1_000)
                             .Build())
                    .AddEventHandler(
                        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyRevocationResponseContext>()
                            .UseScopedHandler<EmptyRevocationResponseHandler>()
                            .SetOrder(OpenIddictServerHandlers.Revocation.ApplyRevocationResponse<OpenIddictServerEvents.ApplyRevocationResponseContext>.Descriptor.Order - 500)
                            .Build())
                    .Configure(options =>
                        options.CodeChallengeMethods.Clear())
                    .Configure(options =>
                        options.CodeChallengeMethods.Add(OpenIddictConstants.CodeChallengeMethods.Sha256))
                    .AddServerKeys(deployment)
                     .DisableAccessTokenEncryption()
                    .UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                     .EnableTokenEndpointPassthrough()
                     .EnableUserInfoEndpointPassthrough()
                     .EnableEndSessionEndpointPassthrough())
                .AddValidation(validation =>
                {
                    validation.UseLocalServer();
                    validation.UseAspNetCore();
                    validation.EnableTokenEntryValidation();
                });

            services.PostConfigure<OpenIddictServerOptions>(server =>
            {
                server.Issuer = options.Issuer;
                server.Scopes.UnionWith(options.Scopes);
                server.Scopes.UnionWith(integrationScopes);
                server.AuthorizationCodeLifetime = options.Lifetimes.AuthorizationCode;
                server.AccessTokenLifetime = options.Lifetimes.AccessToken;
                server.IdentityTokenLifetime = options.Lifetimes.IdentityToken;
                server.RefreshTokenLifetime = options.Lifetimes.RefreshToken;
                server.RequestTokenLifetime = Constants.Selector.TokenLifetime;
            });

            return services;
        }
    }
}
