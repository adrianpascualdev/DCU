using System.ComponentModel.DataAnnotations;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>
    /// Configuración de las cuentas locales de la fase B (sección <c>Identity:LocalAccounts</c>).
    /// </summary>
    /// <remarks>Desactivadas por defecto: sin <see cref="Enabled"/> el host se comporta como en la fase A.</remarks>
    public sealed class LocalAccountsOptions
    {
        /// <summary>Nombre de la sección de configuración.</summary>
        public const string SectionName = @"Identity:LocalAccounts";

        /// <summary>Activa registro, login con contraseña, verificación de correo y recuperación.</summary>
        public bool Enabled { get; init; }

        /// <summary>Ruta del fichero SQLite. Si falta, los datos son volátiles (InMemory).</summary>
        public string? DatabasePath { get; init; }

        /// <summary>
        /// Carpeta donde se escriben los correos simulados. Contiene enlaces de un solo uso: no debe ser pública.
        /// </summary>
        public string? MessageDirectory { get; init; }

        /// <summary>Longitud mínima de la contraseña.</summary>
        [Range(12, 64)]
        public int PasswordMinimumLength { get; init; } = 12;

        /// <summary>Intentos fallidos antes del bloqueo temporal.</summary>
        [Range(3, 20)]
        public int MaximumFailedAttempts { get; init; } = 5;

        /// <summary>Duración del bloqueo temporal.</summary>
        public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(15);

        /// <summary>Vigencia de los enlaces de verificación y recuperación.</summary>
        public TimeSpan LinkLifetime { get; init; } = TimeSpan.FromHours(1);

        /// <summary>Envíos de formularios de cuenta por minuto y dirección IP.</summary>
        [Range(1, 10_000)]
        public int SubmissionsPerMinute { get; init; } = 20;
    }
}
