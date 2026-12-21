using G1.Identity.Mock.Settings;
using Microsoft.AspNetCore.Hosting;
using OpenIddict.Abstractions;

namespace G1.Identity.Mock.Fixtures
{
    /// <summary>
    /// Registra los clientes OAuth acordados con G2, G3 y G4.
    /// </summary>
    public static class IntegrationClients
    {
        /// <summary>
        /// Identificador del cliente público de G2.
        /// </summary>
        public const string G2WebClientId = "g2-web";

        /// <summary>
        /// Identificador del cliente público de G3.
        /// </summary>
        public const string G3WebClientId = "g3-web";

        /// <summary>
        /// Identificador del cliente público de G4.
        /// </summary>
        public const string G4WebClientId = "g4-web";

        /// <summary>
        /// Identificador del cliente de servicio de G3.
        /// </summary>
        public const string G3ServiceClientId = "g3-service";

        /// <summary>
        /// Identificador del cliente de servicio de G4.
        /// </summary>
        public const string G4ServiceClientId = "g4-service";

        /// <summary>
        /// Scope de la API de identidad.
        /// </summary>
        public const string IdentityApiScope = "identity.api";

        /// <summary>
        /// Audiencia de la API de identidad.
        /// </summary>
        public const string IdentityApiAudience = "identity-api";

        /// <summary>
        /// Scope de la API deportiva de G2.
        /// </summary>
        public const string DeportivaApiScope = "deportiva.api";

        /// <summary>
        /// Audiencia de la API deportiva de G2.
        /// </summary>
        public const string DeportivaApiAudience = "deportiva-api";

        /// <summary>
        /// Scope de la API de socios de G3.
        /// </summary>
        public const string SociosApiScope = "socios.api";

        /// <summary>
        /// Audiencia de la API de socios de G3.
        /// </summary>
        public const string SociosApiAudience = "socios-api";

        /// <summary>
        /// Scope de la API de G4.
        /// </summary>
        public const string G4ApiScope = "g4.api";

        /// <summary>
        /// Audiencia de la API de G4.
        /// </summary>
        public const string G4ApiAudience = "g4-api";

        /// <summary>
        /// Permiso de verificación de identidad para G3.
        /// </summary>
        public const string IdentityUsersVerifyPermission = "identity.users.verify";

        /// <summary>
        /// Permiso de lectura de contactos consentidos para G4.
        /// </summary>
        public const string IdentityContactsReadPermission = "identity.contacts.read";

        /// <summary>
        /// Permiso de lectura de ámbito deportivo para G4.
        /// </summary>
        public const string DeportivaScopeReadPermission = "deportiva.scope.read";

        /// <summary>
        /// Permiso de lectura de integración deportiva para G4.
        /// </summary>
        public const string DeportivaIntegrationReadPermission = "deportiva.integration.read";

        /// <summary>
        /// Permiso de lectura del estado de cuotas para G4.
        /// </summary>
        public const string SociosQuotaStatusReadPermission = "socios.quota.status.read";

        /// <summary>
        /// Permiso de lectura de eventos de socios para G4.
        /// </summary>
        public const string SociosEventsReadPermission = "socios.events.read";

        /// <summary>
        /// Permiso de resolución de destinatarios para G4.
        /// </summary>
        public const string SociosRecipientsResolvePermission = "socios.recipients.resolve";

        private static readonly IReadOnlyDictionary<string, string[]> WebClientScopes =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [G2WebClientId] = [DeportivaApiScope],
                [G3WebClientId] = [SociosApiScope, IdentityApiScope],
                // La aplicación conjunta de G4 usa también las API de G2 y G3, con un token por API.
                [G4WebClientId] = [G4ApiScope, IdentityApiScope, DeportivaApiScope, SociosApiScope],
            };

        private static readonly IReadOnlyDictionary<string, string[]> ServiceClientScopes =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [G3ServiceClientId] = [IdentityApiScope],
                [G4ServiceClientId] = [DeportivaApiScope, SociosApiScope, IdentityApiScope],
            };

        private static readonly IReadOnlyDictionary<(string ClientId, string Scope), string[]>
            ServiceClientPermissions = new Dictionary<(string ClientId, string Scope), string[]>
            {
                [(G3ServiceClientId, IdentityApiScope)] = [IdentityUsersVerifyPermission],
                [(G4ServiceClientId, IdentityApiScope)] = [IdentityContactsReadPermission],
                [(G4ServiceClientId, DeportivaApiScope)] =
                    [DeportivaScopeReadPermission, DeportivaIntegrationReadPermission],
                [(G4ServiceClientId, SociosApiScope)] =
                    [
                        SociosQuotaStatusReadPermission,
                        SociosEventsReadPermission,
                        SociosRecipientsResolvePermission,
                    ],
            };

        private static readonly IReadOnlyDictionary<string, string> ApiAudiences =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [IdentityApiScope] = IdentityApiAudience,
                [DeportivaApiScope] = DeportivaApiAudience,
                [SociosApiScope] = SociosApiAudience,
                [G4ApiScope] = G4ApiAudience,
            };

        /// <summary>
        /// Indica si el cliente es uno de los clientes web intergrupales conocidos.
        /// </summary>
        /// <param name="clientId">Identificador del cliente.</param>
        /// <returns><see langword="true"/> cuando es un cliente web acordado.</returns>
        public static bool IsAgreementWebClient(string? clientId)
        {
            return !string.IsNullOrWhiteSpace(clientId) && WebClientScopes.ContainsKey(clientId);
        }

        /// <summary>
        /// Indica si el cliente es uno de los clientes de servicio intergrupales conocidos.
        /// </summary>
        /// <param name="clientId">Identificador del cliente.</param>
        /// <returns><see langword="true"/> cuando es un cliente de servicio acordado.</returns>
        public static bool IsServiceClient(string? clientId)
        {
            return !string.IsNullOrWhiteSpace(clientId) && ServiceClientScopes.ContainsKey(clientId);
        }

        /// <summary>
        /// Indica si el scope pertenece a una API intergrupal conocida.
        /// </summary>
        /// <param name="scope">Scope solicitado.</param>
        /// <returns><see langword="true"/> cuando el scope identifica una API.</returns>
        public static bool IsApiScope(string? scope)
        {
            return !string.IsNullOrWhiteSpace(scope) && ApiAudiences.ContainsKey(scope);
        }

        /// <summary>
        /// Indica si el cliente puede solicitar el scope de API indicado.
        /// </summary>
        /// <param name="clientId">Identificador del cliente web.</param>
        /// <param name="scope">Scope de API solicitado.</param>
        /// <returns><see langword="true"/> cuando el acceso está autorizado por los acuerdos.</returns>
        public static bool IsAllowedWebApiScope(string? clientId, string scope)
        {
            return clientId is not null
                && WebClientScopes.TryGetValue(clientId, out var allowedScopes)
                && allowedScopes.Contains(scope, StringComparer.Ordinal);
        }

        /// <summary>
        /// Resuelve la audiencia de un cliente web a partir de los scopes solicitados.
        /// </summary>
        /// <param name="clientId">Identificador del cliente web.</param>
        /// <param name="scopes">Scopes solicitados.</param>
        /// <param name="audience">Audiencia resuelta.</param>
        /// <returns>
        /// <see langword="false"/> cuando el cliente no es intergrupal, no solicita exactamente
        /// un scope de API o el scope no está autorizado; <see langword="true"/> en caso contrario.
        /// </returns>
        public static bool TryResolveAudience(
            string? clientId,
            IEnumerable<string> scopes,
            out string? audience)
        {
            audience = null;
            if (!IsAgreementWebClient(clientId))
            {
                return false;
            }

            var apiScopes = scopes
                .Where(IsApiScope)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (apiScopes.Length != 1 || !IsAllowedWebApiScope(clientId, apiScopes[0]))
            {
                return false;
            }

            audience = ApiAudiences[apiScopes[0]];
            return true;
        }

        /// <summary>
        /// Resuelve la audiencia y los permisos de un token Client Credentials.
        /// </summary>
        /// <param name="clientId">Identificador del cliente de servicio.</param>
        /// <param name="scopes">Scopes solicitados.</param>
        /// <param name="audience">Audiencia resuelta.</param>
        /// <param name="permissions">Permisos autorizados para la audiencia.</param>
        /// <returns>
        /// <see langword="true"/> solo cuando el cliente es de servicio, solicita exactamente
        /// un scope de API autorizado y existe una matriz de permisos para él.
        /// </returns>
        public static bool TryResolveServiceAccess(
            string? clientId,
            IEnumerable<string> scopes,
            out string? audience,
            out IReadOnlyCollection<string> permissions)
        {
            ArgumentNullException.ThrowIfNull(scopes);
            audience = null;
            permissions = [];
            if (!IsServiceClient(clientId))
            {
                return false;
            }

            var requestedScopes = scopes
                .Where(static scope => !string.IsNullOrWhiteSpace(scope))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (requestedScopes.Length != 1)
            {
                return false;
            }

            var scope = requestedScopes[0];
            if (!ServiceClientPermissions.TryGetValue(
                    (clientId!, scope),
                    out var allowedPermissions))
            {
                return false;
            }

            audience = ApiAudiences[scope];
            permissions = allowedPermissions;
            return true;
        }

        /// <summary>
        /// Registra o actualiza los clientes intergrupales configurados.
        /// </summary>
        /// <param name="serviceProvider">Proveedor de servicios de la aplicación.</param>
        /// <param name="options">Clientes configurados para el entorno.</param>
        /// <param name="cancellationToken">Token de cancelación de la operación.</param>
        /// <returns>Una tarea que representa la inicialización.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="serviceProvider"/> u <paramref name="options"/> son nulos.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Se produce cuando la configuración no respeta los acuerdos intergrupales.
        /// </exception>
        public static Task InitializeAsync(
            IServiceProvider serviceProvider,
            IntegrationClientsOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(serviceProvider);
            ArgumentNullException.ThrowIfNull(options);

            return InitializeAsync(
                serviceProvider,
                options,
                serviceProvider.GetService<IWebHostEnvironment>(),
                cancellationToken);
        }

        /// <summary>
        /// Registra o actualiza los clientes intergrupales configurados y valida sus URIs por entorno.
        /// </summary>
        /// <param name="serviceProvider">Proveedor de servicios de la aplicación.</param>
        /// <param name="options">Clientes configurados para el entorno.</param>
        /// <param name="environment">Entorno de hospedaje usado para validar las URIs.</param>
        /// <param name="cancellationToken">Token de cancelación de la operación.</param>
        /// <returns>Una tarea que representa la inicialización.</returns>
        /// <exception cref="ArgumentNullException">
        /// Se produce cuando <paramref name="serviceProvider"/> u <paramref name="options"/> son nulos.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Se produce cuando la configuración no respeta los acuerdos intergrupales.
        /// </exception>
        public static async Task InitializeAsync(
            IServiceProvider serviceProvider,
            IntegrationClientsOptions options,
            IWebHostEnvironment? environment,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(serviceProvider);
            ArgumentNullException.ThrowIfNull(options);
            Validate(options, environment);

            using var scope = serviceProvider.CreateScope();
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

            foreach (var client in options.WebClients)
            {
                var application = await manager.FindByClientIdAsync(client.ClientId, cancellationToken);
                if (application is null)
                {
                    await manager.CreateAsync(CreateWebClientDescriptor(client), cancellationToken);
                    continue;
                }

                if (!string.Equals(
                        await manager.GetClientTypeAsync(application, cancellationToken),
                        OpenIddictConstants.ClientTypes.Public,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"El cliente web '{client.ClientId}' debe ser público.");
                }

                await manager.UpdateAsync(
                    application,
                    CreateWebClientDescriptor(client),
                    cancellationToken);
            }

            foreach (var client in options.ServiceClients)
            {
                if (string.IsNullOrWhiteSpace(client.ClientSecret))
                {
                    continue;
                }

                var application = await manager.FindByClientIdAsync(client.ClientId, cancellationToken);
                if (application is null)
                {
                    await manager.CreateAsync(CreateServiceClientDescriptor(client), cancellationToken);
                    continue;
                }

                if (!string.Equals(
                        await manager.GetClientTypeAsync(application, cancellationToken),
                        OpenIddictConstants.ClientTypes.Confidential,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"El cliente de servicio '{client.ClientId}' debe ser confidencial.");
                }

                await manager.UpdateAsync(
                    application,
                    CreateServiceClientDescriptor(client),
                    cancellationToken);
            }
        }

        private static OpenIddictApplicationDescriptor CreateWebClientDescriptor(
            IntegrationWebClientOptions client)
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = client.ClientId,
                ClientType = OpenIddictConstants.ClientTypes.Public,
                ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
                DisplayName = $"Cliente web {client.ClientId}",
                RedirectUris = { new Uri(client.RedirectUri, UriKind.Absolute) },
                PostLogoutRedirectUris = { new Uri(client.PostLogoutRedirectUri, UriKind.Absolute) },
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    OpenIddictConstants.Permissions.Endpoints.EndSession,
                    OpenIddictConstants.Permissions.Endpoints.Token,
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    OpenIddictConstants.Permissions.ResponseTypes.Code,
                    OpenIddictConstants.Permissions.Scopes.Profile,
                },
                Requirements =
                {
                    OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
                },
            };

            descriptor.RedirectUris.UnionWith(
                client.AdditionalRedirectUris.Select(static uri => new Uri(uri, UriKind.Absolute)));
            descriptor.PostLogoutRedirectUris.UnionWith(
                client.AdditionalPostLogoutRedirectUris.Select(static uri => new Uri(uri, UriKind.Absolute)));

            foreach (var scope in client.Scopes)
            {
                descriptor.Permissions.Add(OpenIddictConstants.Permissions.Prefixes.Scope + scope);
            }

            return descriptor;
        }

        private static OpenIddictApplicationDescriptor CreateServiceClientDescriptor(
            IntegrationServiceClientOptions client)
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = client.ClientId,
                ClientSecret = client.ClientSecret,
                ClientType = OpenIddictConstants.ClientTypes.Confidential,
                ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
                DisplayName = $"Cliente de servicio {client.ClientId}",
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Token,
                    OpenIddictConstants.Permissions.GrantTypes.ClientCredentials,
                },
            };

            foreach (var scope in client.Scopes)
            {
                descriptor.Permissions.Add(OpenIddictConstants.Permissions.Prefixes.Scope + scope);
            }

            return descriptor;
        }

        private static void Validate(
            IntegrationClientsOptions options,
            IWebHostEnvironment? environment)
        {
            var clientIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var client in options.WebClients)
            {
                ValidateClientId(client.ClientId, clientIds);
                if (!WebClientScopes.TryGetValue(client.ClientId, out var allowedScopes))
                {
                    throw new InvalidOperationException(
                        $"El cliente web '{client.ClientId}' no está autorizado por los acuerdos intergrupales.");
                }

                foreach (var uri in client.AdditionalRedirectUris.Prepend(client.RedirectUri))
                {
                    ValidateRedirectUri(client.ClientId, uri, nameof(client.RedirectUri), environment);
                }

                foreach (var uri in client.AdditionalPostLogoutRedirectUris.Prepend(client.PostLogoutRedirectUri))
                {
                    ValidateRedirectUri(client.ClientId, uri, nameof(client.PostLogoutRedirectUri), environment);
                }

                ValidateScopes(client.ClientId, client.Scopes, allowedScopes);
            }

            foreach (var client in options.ServiceClients)
            {
                ValidateClientId(client.ClientId, clientIds);
                if (!ServiceClientScopes.TryGetValue(client.ClientId, out var allowedScopes))
                {
                    throw new InvalidOperationException(
                        $"El cliente de servicio '{client.ClientId}' no está autorizado por los acuerdos intergrupales.");
                }

                ValidateScopes(client.ClientId, client.Scopes, allowedScopes);
                if (client.Scopes.Any(scope =>
                        !ServiceClientPermissions.ContainsKey((client.ClientId, scope))))
                {
                    throw new InvalidOperationException(
                        $"El cliente de servicio '{client.ClientId}' tiene un scope sin permisos autorizados.");
                }
            }
        }

        private static void ValidateClientId(string clientId, HashSet<string> clientIds)
        {
            if (string.IsNullOrWhiteSpace(clientId) || !clientIds.Add(clientId))
            {
                throw new InvalidOperationException(
                    "Los identificadores de los clientes intergrupales deben ser únicos y no vacíos.");
            }
        }

        private static void ValidateRedirectUri(
            string clientId,
            string value,
            string parameter,
            IWebHostEnvironment? environment)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(uri.Fragment)
                || value.Contains('*', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"La URI {parameter} del cliente '{clientId}' debe ser absoluta HTTPS, exacta y sin fragmento.");
            }

            if (environment is not null
                && !IsDevelopmentOrTesting(environment)
                && uri.IsLoopback)
            {
                throw new InvalidOperationException(
                    $"La URI {parameter} del cliente '{clientId}' no puede apuntar a loopback fuera de Development o Testing.");
            }
        }

        private static bool IsDevelopmentOrTesting(IWebHostEnvironment environment)
        {
            return string.Equals(environment.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    environment.EnvironmentName,
                    Constants.Environments.Testing,
                    StringComparison.OrdinalIgnoreCase);
        }

        private static void ValidateScopes(
            string clientId,
            IReadOnlyList<string> scopes,
            IReadOnlyCollection<string> allowedScopes)
        {
            if (scopes.Count == 0
                || scopes.Any(static scope => string.IsNullOrWhiteSpace(scope))
                || scopes.Distinct(StringComparer.Ordinal).Count() != scopes.Count
                || scopes.Any(scope => !allowedScopes.Contains(scope, StringComparer.Ordinal)))
            {
                throw new InvalidOperationException(
                    $"Los scopes del cliente '{clientId}' deben ser API permitidas, únicas, explícitas y no pueden incluir offline_access.");
            }
        }
    }
}
