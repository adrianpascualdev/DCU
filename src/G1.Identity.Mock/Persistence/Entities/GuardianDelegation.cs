namespace G1.Identity.Mock.Persistence.Entities
{
    /// <summary>
    /// Relación de delegación tutor-menor para los contratos intergrupales con G2 y G3 (G1.md v1.1).
    /// </summary>
    public sealed class GuardianDelegation
    {
        /// <summary>
        /// Identificador opaco único de la delegación.
        /// </summary>
        public string Id { get; set; } = String.Empty;

        /// <summary>
        /// Identificador opaco del tutor (actor de la delegación; FK a <see cref="MockPersona.UserId"/>).
        /// </summary>
        public string GuardianUserId { get; set; } = String.Empty;

        /// <summary>
        /// Identificador opaco del menor tutelado (FK a <see cref="MockPersona.UserId"/>).
        /// </summary>
        public string SubjectUserId { get; set; } = String.Empty;

        /// <summary>
        /// Estado de la delegación (<c>active</c> cuando está vigente).
        /// </summary>
        public string Status { get; set; } = @"active";

        /// <summary>
        /// Lista de módulos autorizados para la delegación (subconjunto no vacío de <c>deportiva</c> y <c>socios</c>).
        /// </summary>
        public List<string> Modules { get; set; } = new List<string>();

        /// <summary>
        /// Fecha y hora UTC desde la que la delegación es válida.
        /// </summary>
        public DateTimeOffset ValidFromUtc { get; set; }

        /// <summary>
        /// Fecha y hora UTC opcional de expiración de la delegación.
        /// </summary>
        public DateTimeOffset? ValidUntilUtc { get; set; }

        /// <summary>
        /// Fecha y hora UTC en la que la delegación fue revocada; <see langword="null"/> si no está revocada.
        /// </summary>
        public DateTimeOffset? RevokedAtUtc { get; set; }

        /// <summary>
        /// Indica si la delegación está activa y vigente en el instante UTC indicado.
        /// </summary>
        /// <param name="utcNow">Instante UTC de referencia.</param>
        /// <returns><see langword="true"/> si el estado es <c>active</c>, no está revocada, está en vigencia y tiene módulos.</returns>
        public bool IsActive(DateTimeOffset utcNow)
        {
            return String.Equals(Status, @"active", StringComparison.Ordinal)
                && RevokedAtUtc is null
                && ValidFromUtc <= utcNow
                && (ValidUntilUtc is null || utcNow < ValidUntilUtc.Value)
                && Modules.Count > 0;
        }
    }
}
