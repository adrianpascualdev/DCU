namespace G1.Identity.Mock.Hosting
{
    /// <summary>
    /// Ajustes de un entorno desplegado (sección <c>Identity:Deployment</c>). Sin ellos, el host se comporta como en local.
    /// </summary>
    /// <remarks>Las claves y la contraseña son secretos: se dan por configuración del entorno, nunca en el repositorio.</remarks>
    public sealed class DeploymentOptions
    {
        /// <summary>Nombre de la sección de configuración.</summary>
        public const string SectionName = @"Identity:Deployment";

        /// <summary>Clave RSA de firma (PKCS#8 en Base64). Sin ella se usa una efímera, que cambia en cada reinicio.</summary>
        public string? SigningKey { get; init; }

        /// <summary>Clave RSA de cifrado (PKCS#8 en Base64), distinta de la de firma.</summary>
        public string? EncryptionKey { get; init; }

        /// <summary>Carpeta persistente de las claves de Data Protection (cookies y antiforgery).</summary>
        public string? DataProtectionDirectory { get; init; }

        /// <summary>
        /// Contraseña compartida que protege el selector de personas y los endpoints del mock en un entorno accesible por red.
        /// </summary>
        public string? TestAccessPassword { get; init; }

        internal const int MinimumPasswordLength = 16;

        internal bool HasServerKeys => !string.IsNullOrWhiteSpace(SigningKey);

        /// <summary>Comprueba la coherencia de los ajustes al arrancar, sin incluir valores secretos en el error.</summary>
        /// <exception cref="InvalidOperationException">Falta una clave o la contraseña es demasiado corta.</exception>
        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(SigningKey) != string.IsNullOrWhiteSpace(EncryptionKey))
            {
                throw new InvalidOperationException(
                    $"Configura {SectionName}:SigningKey y {SectionName}:EncryptionKey a la vez, o ninguna.");
            }

            if (HasServerKeys && string.Equals(SigningKey, EncryptionKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Las claves de firma y de cifrado deben ser distintas.");
            }

            if (!string.IsNullOrEmpty(TestAccessPassword) && TestAccessPassword.Length < MinimumPasswordLength)
            {
                throw new InvalidOperationException(
                    $"{SectionName}:TestAccessPassword debe tener al menos {MinimumPasswordLength} caracteres.");
            }
        }
    }
}
