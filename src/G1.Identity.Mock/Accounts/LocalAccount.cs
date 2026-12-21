using Microsoft.AspNetCore.Identity;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>
    /// Credenciales de una persona registrada. <see cref="IdentityUser{TKey}.Id"/> es su <c>userId</c> (<c>usr_</c>);
    /// el perfil vive en <c>MockPersonas</c>, que es lo que consultan los contratos de identidad.
    /// </summary>
    public sealed class LocalAccount : IdentityUser
    {
        /// <summary>
        /// Valor de <c>MockPersona.FixtureVersion</c> que distingue un perfil registrado de una persona ficticia.
        /// </summary>
        internal const string ProfileMarker = @"local-account";

        /// <summary>Momento del registro (UTC).</summary>
        public DateTimeOffset CreatedAtUtc { get; init; }
    }
}
