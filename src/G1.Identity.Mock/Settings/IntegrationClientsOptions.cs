namespace G1.Identity.Mock.Settings
{
    /// <summary>
    /// Clientes OAuth acordados con G2, G3 y G4, configurables por entorno.
    /// </summary>
    /// <remarks>
    /// Las URI y los secretos provienen de configuración. Los secretos de servicio
    /// nunca se incluyen en el repositorio: se aportan mediante variables de entorno
    /// o el gestor de secretos del despliegue.
    /// </remarks>
    public sealed class IntegrationClientsOptions
    {
        /// <summary>
        /// Aplicaciones de navegador públicas.
        /// </summary>
        public IReadOnlyList<IntegrationWebClientOptions> WebClients { get; init; } = [];

        /// <summary>
        /// Identidades de servicio confidenciales.
        /// </summary>
        public IReadOnlyList<IntegrationServiceClientOptions> ServiceClients { get; init; } = [];

        /// <summary>
        /// Obtiene los scopes de API declarados por todos los clientes intergrupales.
        /// </summary>
        /// <returns>Scopes distintos y no vacíos.</returns>
        public IReadOnlyCollection<string> GetAllScopes()
        {
            return WebClients.SelectMany(static client => client.Scopes)
                .Concat(ServiceClients.SelectMany(static client => client.Scopes))
                .Where(static scope => !string.IsNullOrWhiteSpace(scope))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
    }

    /// <summary>
    /// Cliente público de navegador con Authorization Code + PKCE S256.
    /// </summary>
    public sealed class IntegrationWebClientOptions
    {
        /// <summary>
        /// Identificador OAuth del cliente.
        /// </summary>
        public string ClientId { get; init; } = string.Empty;

        /// <summary>
        /// URI exacta de retorno registrada.
        /// </summary>
        public string RedirectUri { get; init; } = string.Empty;

        /// <summary>
        /// URI exacta de retorno posterior al cierre de sesión.
        /// </summary>
        public string PostLogoutRedirectUri { get; init; } = string.Empty;

        /// <summary>
        /// Otras URI exactas de retorno, por ejemplo la de la aplicación publicada además de la local.
        /// </summary>
        public IReadOnlyList<string> AdditionalRedirectUris { get; init; } = [];

        /// <summary>
        /// Otras URI exactas de retorno posterior al cierre de sesión.
        /// </summary>
        public IReadOnlyList<string> AdditionalPostLogoutRedirectUris { get; init; } = [];

        /// <summary>
        /// Scopes de API solicitables por el cliente.
        /// </summary>
        public IReadOnlyList<string> Scopes { get; init; } = [];
    }

    /// <summary>
    /// Cliente confidencial de servicio con Client Credentials.
    /// </summary>
    public sealed class IntegrationServiceClientOptions
    {
        /// <summary>
        /// Identificador OAuth del cliente de servicio.
        /// </summary>
        public string ClientId { get; init; } = string.Empty;

        /// <summary>
        /// Secreto aportado por el entorno. Si falta, el cliente no se registra.
        /// </summary>
        public string? ClientSecret { get; init; }

        /// <summary>
        /// Scopes de API solicitables por el cliente de servicio.
        /// </summary>
        public IReadOnlyList<string> Scopes { get; init; } = [];
    }
}
