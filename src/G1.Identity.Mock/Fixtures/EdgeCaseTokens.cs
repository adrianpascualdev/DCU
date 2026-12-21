namespace G1.Identity.Mock.Fixtures
{
    /// <summary>
    /// Escenarios de access token reservados para pruebas controladas.
    /// </summary>
    internal static class EdgeCaseTokens
    {
        internal const string ParameterName = "mock_token_scenario";
        internal const string Expired = "token.expired";
        internal const string Revoked = "token.revoked";
        internal const string WrongAudience = "token.wrong-audience";
        internal const string InvalidSignature = "token.invalid-signature";
        internal const string WrongAudienceValue = "mock-wrong-audience";
    }
}
