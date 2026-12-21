using System.Diagnostics.CodeAnalysis;
using System.Net;
using G1.Identity.Mock.Resources;
using Microsoft.AspNetCore.HttpOverrides;
using AspNetForwardedHeadersOptions = Microsoft.AspNetCore.Builder.ForwardedHeadersOptions;
using IPNetwork = System.Net.IPNetwork;

namespace G1.Identity.Mock.Settings
{
    /// <summary>
    /// Traduce y valida la configuración de cabeceras reenviadas hacia las opciones de ASP.NET Core.
    /// </summary>
    internal static class ForwardedHeadersConfiguration
    {
        /// <summary>
        /// Comprueba que un valor sea una dirección IP concreta sin espacios alrededor.
        /// </summary>
        /// <param name="value">Valor configurado.</param>
        /// <param name="address">Dirección IP interpretada cuando el valor es válido.</param>
        /// <returns><see langword="true"/> si el valor representa una dirección IP válida.</returns>
        internal static bool TryParseProxy(string? value, out IPAddress? address)
        {
            address = null;
            if (!IsTrimmedNonEmpty(value) || !IPAddress.TryParse(value, out var parsed))
            {
                return false;
            }

            address = parsed;
            return true;
        }

        /// <summary>
        /// Comprueba que un valor sea una red CIDR válida.
        /// </summary>
        /// <param name="value">Valor configurado.</param>
        /// <param name="network">Red interpretada cuando el valor es válido.</param>
        /// <returns><see langword="true"/> si el valor representa una red CIDR válida.</returns>
        internal static bool TryParseNetwork(string? value, out IPNetwork network)
        {
            network = default;
            return IsTrimmedNonEmpty(value)
                && value.Contains('/', StringComparison.Ordinal)
                && IPNetwork.TryParse(value, out network)
                && network.PrefixLength > 0;
        }

        /// <summary>
        /// Comprueba que un host permitido sea un nombre exacto, sin esquema, puerto ni comodines.
        /// </summary>
        /// <param name="value">Host configurado.</param>
        /// <returns><see langword="true"/> si el host es exacto y utilizable por el middleware.</returns>
        internal static bool IsValidAllowedHost(string? value)
        {
            return IsTrimmedNonEmpty(value)
                && !value.Contains('*')
                && !value.Contains('/')
                && !value.Contains('\\')
                && !value.Contains(':')
                && !value.Contains('@')
                && !value.Any(char.IsWhiteSpace)
                && Uri.CheckHostName(value) is UriHostNameType.Dns or UriHostNameType.IPv4;
        }

        /// <summary>
        /// Aplica la configuración validada a las opciones del middleware de cabeceras reenviadas.
        /// </summary>
        /// <param name="target">Opciones de ASP.NET Core que se rellenan.</param>
        /// <param name="settings">Configuración propia ya validada.</param>
        internal static void Apply(AspNetForwardedHeadersOptions target, ForwardedHeadersOptions settings)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(settings);

            // Se parte siempre de cero: los valores por defecto del framework incluyen loopback
            // y no deben convertirse en confianza implícita.
            target.KnownProxies.Clear();
            target.KnownIPNetworks.Clear();
            target.AllowedHosts = new List<string>();
            target.ForwardLimit = settings.ForwardLimit;
            target.RequireHeaderSymmetry = false;

            if (!settings.Enabled)
            {
                target.ForwardedHeaders = ForwardedHeaders.None;
                return;
            }

            foreach (var proxy in settings.KnownProxies)
            {
                if (!TryParseProxy(proxy, out var address) || address is null)
                {
                    throw new InvalidOperationException(IdentityMessages.ForwardedHeadersInvalidProxy);
                }

                target.KnownProxies.Add(address);
            }

            foreach (var network in settings.KnownNetworks)
            {
                if (!TryParseNetwork(network, out var parsed))
                {
                    throw new InvalidOperationException(IdentityMessages.ForwardedHeadersInvalidNetwork);
                }

                target.KnownIPNetworks.Add(parsed);
            }

            // Defensa en profundidad: el middleware de ASP.NET Core interpreta una lista de
            // confianza vacía como confianza en cualquier origen. Nunca se llega a ese estado.
            if (target.KnownProxies.Count == 0 && target.KnownIPNetworks.Count == 0)
            {
                target.ForwardedHeaders = ForwardedHeaders.None;
                throw new InvalidOperationException(IdentityMessages.ForwardedHeadersTrustRequired);
            }

            target.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            if (settings.AllowedHosts.Count > 0)
            {
                target.ForwardedHeaders |= ForwardedHeaders.XForwardedHost;
                target.AllowedHosts = settings.AllowedHosts.ToList();
            }
        }

        private static bool IsTrimmedNonEmpty([NotNullWhen(true)] string? value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && string.Equals(value, value.Trim(), StringComparison.Ordinal);
        }
    }
}
