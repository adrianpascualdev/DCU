using System.ComponentModel.DataAnnotations;
using G1.Identity.Mock.Resources;

namespace G1.Identity.Mock.Settings
{
    /// <summary>
    /// Configuración de confianza para las cabeceras reenviadas por un proxy inverso.
    /// </summary>
    /// <remarks>
    /// Por defecto el procesamiento está deshabilitado y no se confía en ningún proxy.
    /// Cuando se habilita se exige al menos una dirección IP o una red CIDR explícita, salvo en el modo
    /// <see cref="TrustAppServiceFrontEnd"/>. Se procesan <c>X-Forwarded-Proto</c>, <c>X-Forwarded-For</c>
    /// y, si se declara <see cref="AllowedHosts"/>, <c>X-Forwarded-Host</c>.
    /// </remarks>
    public sealed class ForwardedHeadersOptions
    {
        /// <summary>
        /// Activa el procesamiento de cabeceras reenviadas. Valor por defecto: <see langword="false"/>.
        /// </summary>
        public bool Enabled { get; init; }

        /// <summary>
        /// Confía en el frontal de Azure App Service, cuya dirección no se conoce de antemano.
        /// Valor por defecto: <see langword="false"/>.
        /// </summary>
        /// <remarks>
        /// Solo es seguro si todas las peticiones llegan a través de ese frontal: con otra vía de entrada,
        /// cualquiera podría inyectar las cabeceras. Es incompatible con listas de confianza, exige
        /// <see cref="ForwardLimit"/> igual a 1 y solo arranca dentro de App Service.
        /// </remarks>
        public bool TrustAppServiceFrontEnd { get; init; }

        /// <summary>
        /// Direcciones IP de los proxies de confianza.
        /// </summary>
        public IReadOnlyList<string> KnownProxies { get; init; } = Array.Empty<string>();

        /// <summary>
        /// Redes CIDR de los proxies de confianza.
        /// </summary>
        public IReadOnlyList<string> KnownNetworks { get; init; } = Array.Empty<string>();

        /// <summary>
        /// Número máximo de saltos de proxy procesados por petición.
        /// </summary>
        [Range(
            1,
            10,
            ErrorMessageResourceType = typeof(IdentityMessages),
            ErrorMessageResourceName = nameof(IdentityMessages.ForwardedHeadersLimitRange))]
        public int ForwardLimit { get; init; } = 1;

        /// <summary>
        /// Hosts exactos autorizados en <c>X-Forwarded-Host</c>. Si la lista está vacía,
        /// esa cabecera no se procesa y el host de la petición no se modifica.
        /// </summary>
        public IReadOnlyList<string> AllowedHosts { get; init; } = Array.Empty<string>();
    }
}
