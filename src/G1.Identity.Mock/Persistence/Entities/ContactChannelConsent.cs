namespace G1.Identity.Mock.Persistence.Entities
{
    /// <summary>
    /// Canal de contacto y estado de consentimiento de una persona para un propósito concreto (G1.md v1.1, D-021).
    /// </summary>
    /// <remarks>
    /// Permite modelar tanto canales verificados y consentidos como canales pendientes de verificación
    /// o sin consentimiento para los fixtures del mock y los contratos intergrupales de la versión 2.0.0.
    /// </remarks>
    public sealed class ContactChannelConsent
    {
        /// <summary>
        /// Identificador opaco único del registro de canal y consentimiento.
        /// </summary>
        public string Id { get; set; } = String.Empty;

        /// <summary>
        /// Identificador opaco de la persona titular del canal (FK a <see cref="MockPersona.UserId"/>).
        /// </summary>
        public string UserId { get; set; } = String.Empty;

        /// <summary>
        /// Tipo de canal de contacto (<c>email</c> o <c>phone</c>).
        /// </summary>
        public string Type { get; set; } = String.Empty;

        /// <summary>
        /// Dirección del canal (correo electrónico o teléfono en formato E.164).
        /// </summary>
        public string Address { get; set; } = String.Empty;

        /// <summary>
        /// Indica si el canal ha sido verificado.
        /// </summary>
        public bool Verified { get; set; }

        /// <summary>
        /// Propósito del consentimiento (por ejemplo, <c>club-notification</c>).
        /// </summary>
        public string Purpose { get; set; } = String.Empty;

        /// <summary>
        /// Fecha y hora UTC en la que se otorgó el consentimiento; <see langword="null"/> si no está consentido.
        /// </summary>
        public DateTimeOffset? ConsentedAtUtc { get; set; }

        /// <summary>
        /// Fecha y hora UTC en la que se revocó el consentimiento; <see langword="null"/> si sigue vigente.
        /// </summary>
        public DateTimeOffset? RevokedAtUtc { get; set; }

        /// <summary>
        /// Identificador opaco del tutor que otorga el consentimiento en el caso de menores de edad.
        /// </summary>
        public string? GuardianUserId { get; set; }

        /// <summary>
        /// Indica si existe un consentimiento activo (otorgado y no revocado) sobre este canal.
        /// </summary>
        /// <returns><see langword="true"/> si <see cref="ConsentedAtUtc"/> tiene valor y <see cref="RevokedAtUtc"/> es nulo.</returns>
        public bool IsConsented()
        {
            return ConsentedAtUtc is not null && RevokedAtUtc is null;
        }

        /// <summary>
        /// Indica si el canal está verificado, consentido y autorizado para el propósito indicado.
        /// </summary>
        /// <param name="purpose">Propósito solicitado (por ejemplo, <c>club-notification</c>).</param>
        /// <returns><see langword="true"/> cuando el canal cumple todas las condiciones de autorización.</returns>
        public bool IsAuthorizedForPurpose(string purpose)
        {
            return Verified
                && IsConsented()
                && String.Equals(Purpose, purpose, StringComparison.Ordinal);
        }
    }
}
