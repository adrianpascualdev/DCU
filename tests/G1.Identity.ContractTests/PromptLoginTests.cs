using System.Net;
using System.Text.Json;
using G1.Identity.Mock.Fixtures;
using Microsoft.AspNetCore.WebUtilities;

namespace G1.Identity.ContractTests
{
    /// <summary>
    /// Comprueba que una aplicación puede pedir otra persona aunque la sesión SSO siga activa.
    /// </summary>
    public sealed class PromptLoginTests
    {
        private const string RedirectUri = "https://localhost:5173/auth/callback";
        private const string Verifier = "verificador-pkce-seguro-para-prompt-12345678901234";

        [Theory]
        [InlineData("login")]
        [InlineData("select_account")]
        public async Task PromptShowsTheSelectorAgainAndAllowsAnotherPerson(string prompt)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);

            // El primer acceso también lleva prompt: tras elegir persona no debe volver al selector.
            var first = await StartAsync(host.Client, prompt, cancellationToken);
            Assert.Equal("usr_player_minor", await SelectAndExchangeAsync(host.Client, first, "player.minor", cancellationToken));

            var second = await StartAsync(host.Client, prompt, cancellationToken);
            Assert.Equal("usr_coach_ana", await SelectAndExchangeAsync(host.Client, second, "coach.ana", cancellationToken));

            // Haberse identificado para una solicitud no sirve para la siguiente.
            var third = await StartAsync(host.Client, prompt, cancellationToken);
            Assert.Equal("/identity/select-persona", third.AbsolutePath);
        }

        [Fact]
        public async Task WithoutPromptTheActiveSessionIsReused()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(cancellationToken);
            var first = await StartAsync(host.Client, null, cancellationToken);
            await SelectAndExchangeAsync(host.Client, first, "player.minor", cancellationToken);

            var second = await StartAsync(host.Client, null, cancellationToken);

            Assert.Equal(RedirectUri, second.GetLeftPart(UriPartial.Path));
            Assert.Equal("usr_player_minor", await ExchangeAsync(host.Client, second, cancellationToken));
        }

        [Fact]
        public async Task TheSsoSessionLastsTheIdleTimeoutAndIsRenewedWithUse()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var time = new MutableTimeProvider(DateTimeOffset.UtcNow);
            await using var host = await TokenValidationTests.OidcHost.CreateAsync(
                cancellationToken,
                time,
                configuration: new Dictionary<string, string?> { ["Identity:RateLimits:Authorization"] = "50" });
            var first = await StartAsync(host.Client, null, cancellationToken);
            await SelectAndExchangeAsync(host.Client, first, "player.minor", cancellationToken);

            // Con el token de 5 minutos ya caducado, la aplicación obtiene otro sin volver al selector.
            time.Advance(TimeSpan.FromMinutes(6));
            var renewed = await StartAsync(host.Client, null, cancellationToken);
            Assert.Equal("usr_player_minor", await ExchangeAsync(host.Client, renewed, cancellationToken));

            // Usarla pasada la mitad del plazo la renueva: a los 40 minutos del acceso sigue activa.
            time.Advance(TimeSpan.FromMinutes(14));
            await StartAsync(host.Client, null, cancellationToken);
            time.Advance(TimeSpan.FromMinutes(20));
            var active = await StartAsync(host.Client, null, cancellationToken);
            Assert.Equal(RedirectUri, active.GetLeftPart(UriPartial.Path));

            time.Advance(TimeSpan.FromMinutes(31));
            var expired = await StartAsync(host.Client, null, cancellationToken);
            Assert.Equal("/identity/select-persona", expired.AbsolutePath);
        }

        private static async Task<Uri> StartAsync(HttpClient client, string? prompt, CancellationToken cancellationToken)
        {
            var challenge = TokenValidationTests.CreateS256Challenge(Verifier);
            var promptParameter = prompt is null ? string.Empty : $"&prompt={prompt}";
            using var authorize = await client.GetAsync(
                $"/connect/authorize?client_id={IntegrationClients.G4WebClientId}&redirect_uri={Uri.EscapeDataString(RedirectUri)}&response_type=code&scope=openid%20profile%20g4.api&state=prompt-state&nonce=prompt-nonce&code_challenge={challenge}&code_challenge_method=S256{promptParameter}",
                cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
            using var next = await client.GetAsync(authorize.Headers.Location!.OriginalString, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, next.StatusCode);
            return new Uri(client.BaseAddress!, next.Headers.Location!);
        }

        private static async Task<string?> SelectAndExchangeAsync(
            HttpClient client, Uri selector, string personaKey, CancellationToken cancellationToken)
        {
            Assert.Equal("/identity/select-persona", selector.AbsolutePath);
            var query = QueryHelpers.ParseQuery(selector.Query);
            using var selectorPage = await client.GetAsync(selector.PathAndQuery, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, selectorPage.StatusCode);
            var page = await selectorPage.Content.ReadAsStringAsync(cancellationToken);
            const string marker = "data-antiforgery=\"";
            var start = page.IndexOf(marker, StringComparison.Ordinal);
            Assert.NotEqual(-1, start);
            start += marker.Length;
            using var selection = await client.PostAsync(
                "/identity/select-persona",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["requestUri"] = query["requestUri"].ToString(),
                    ["clientId"] = query["clientId"].ToString(),
                    ["personaKey"] = personaKey,
                    ["__RequestVerificationToken"] = WebUtility.HtmlDecode(page[start..page.IndexOf('"', start)]),
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, selection.StatusCode);
            using var callback = await client.GetAsync(selection.Headers.Location!.OriginalString, cancellationToken);
            Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
            return await ExchangeAsync(client, callback.Headers.Location!, cancellationToken);
        }

        private static async Task<string?> ExchangeAsync(HttpClient client, Uri callback, CancellationToken cancellationToken)
        {
            Assert.Equal(RedirectUri, callback.GetLeftPart(UriPartial.Path));
            using var response = await client.PostAsync(
                "/connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["client_id"] = IntegrationClients.G4WebClientId,
                    ["code"] = QueryHelpers.ParseQuery(callback.Query)["code"].ToString(),
                    ["redirect_uri"] = RedirectUri,
                    ["code_verifier"] = Verifier,
                }),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var payload = tokens.RootElement.GetProperty("access_token").GetString()!.Split('.')[1];
            using var claims = JsonDocument.Parse(WebEncoders.Base64UrlDecode(payload));
            return claims.RootElement.GetProperty("sub").GetString();
        }

        private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
        {
            private DateTimeOffset _now = now;

            public override DateTimeOffset GetUtcNow() => _now;

            internal void Advance(TimeSpan elapsed) => _now += elapsed;
        }
    }
}
