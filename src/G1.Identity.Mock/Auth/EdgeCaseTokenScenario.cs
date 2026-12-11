namespace G1.Identity.Mock.Auth
{
    /// <summary>
    /// Conserva el escenario de token exclusivamente durante una petición OAuth de pruebas.
    /// </summary>
    internal sealed class EdgeCaseTokenScenario
    {
        internal string? Value { get; set; }
    }
}
