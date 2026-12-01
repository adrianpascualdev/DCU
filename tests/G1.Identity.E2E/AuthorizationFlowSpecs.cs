using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Playwright;

namespace G1.Identity.E2E
{
    /// <summary>
    /// Prueba el selector en Chromium contra un proveedor OpenIddict real arrancado aparte.
    /// </summary>
    [Collection(nameof(SelectorBrowserCollection))]
    public sealed class AuthorizationFlowSpecs(SelectorBrowserFixture browser)
    {
        private const string OriginVariable = "G1_OIDC_ORIGIN";
        private const string ClientId = "cli_mock_spa";
        private const string Callback = "https://localhost:3000/callback";

        /// <summary>
        /// Indica si se ha solicitado una prueba con el proveedor externo de desarrollo.
        /// </summary>
        public static bool IsEnabled =>
            SelectorBrowserFixture.IsEnabled && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OriginVariable));

        /// <summary>
        /// Completa la navegación y canjea el código desde el arnés del cliente.
        /// </summary>
        [Fact(SkipType = typeof(AuthorizationFlowSpecs), SkipUnless = nameof(IsEnabled),
            Skip = "Arranca el proveedor OAuth real y configura G1_OIDC_ORIGIN y G1_RUN_SELECTOR_E2E=1.")]
        public async Task HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage()
        {
            var origin = new Uri(Environment.GetEnvironmentVariable(OriginVariable)!, UriKind.Absolute);
            Assert.True(origin.IsLoopback && origin.Scheme == "https" && origin.AbsolutePath == "/"
                && origin.Query.Length == 0 && origin.Fragment.Length == 0 && origin.UserInfo.Length == 0,
                "G1_OIDC_ORIGIN debe ser un origen HTTPS de loopback.");

            var state = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
            var nonce = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
            var verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
            var authorizationUrl = QueryHelpers.AddQueryString(new Uri(origin, "/connect/authorize").AbsoluteUri,
                new Dictionary<string, string?>
                {
                    ["client_id"] = ClientId,
                    ["redirect_uri"] = Callback,
                    ["response_type"] = "code",
                    ["scope"] = "openid profile identity.api offline_access",
                    ["state"] = state,
                    ["nonce"] = nonce,
                    ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
                    ["code_challenge_method"] = "S256",
                });

            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var browserTokenRequests = 0;
            page.Request += (_, request) =>
            {
                if (new Uri(request.Url).AbsolutePath == "/connect/token")
                {
                    Interlocked.Increment(ref browserTokenRequests);
                }
            };

            var rendered = await page.GotoAsync(authorizationUrl);
            Assert.Equal(200, rendered?.Status);
            Assert.Equal("/identity/select-persona", new Uri(page.Url).AbsolutePath);
            var selector = page.GetByRole(AriaRole.Combobox);
            await selector.SelectOptionAsync(SelectorBrowserFixture.PersonaKey);
            await AssertEmptyBrowserStorageAsync(page);

            var callbackTask = page.WaitForResponseAsync(response =>
                new Uri(response.Url).GetLeftPart(UriPartial.Path) == Callback && response.Request.IsNavigationRequest);
            var selectionTask = page.RunAndWaitForResponseAsync(
                () => page.GetByRole(AriaRole.Button, new() { Name = "Continuar", Exact = true }).ClickAsync(),
                response => response.Request.Method == "POST"
                    && new Uri(response.Url).AbsolutePath == "/identity/select-persona");
            await Task.WhenAll(selectionTask, callbackTask);
            var selection = await selectionTask;
            Assert.Equal(303, selection.Status);
            Assert.True(selection.Request.IsNavigationRequest);
            var resumed = selection.Request.RedirectedTo;
            Assert.NotNull(resumed);
            Assert.Equal("GET", resumed.Method);
            Assert.Equal("/connect/authorize", new Uri(resumed.Url).AbsolutePath);

            var callback = await callbackTask;
            Assert.Equal(200, callback.Status);
            await page.WaitForURLAsync($"{Callback}?*");
            var query = QueryHelpers.ParseQuery(new Uri(callback.Url).Query);
            Assert.False(query.ContainsKey("error"));
            Assert.Equal(state, Assert.Single(query["state"]));
            var code = Assert.Single(query["code"]);
            Assert.False(string.IsNullOrWhiteSpace(code));

            // El arnés actúa como cliente OAuth; el navegador no ejecuta el canje.
            var api = context.APIRequest;
            var tokenUrl = new Uri(origin, "/connect/token").AbsoluteUri;
            var grant = api.CreateFormData();
            grant.Set("client_id", ClientId);
            grant.Set("redirect_uri", Callback);
            grant.Set("grant_type", "authorization_code");
            grant.Set("code", code);
            grant.Set("code_verifier", verifier);
            var exchange = await api.PostAsync(tokenUrl, new() { Form = grant, MaxRedirects = 0 });
            Assert.Equal(200, exchange.Status);
            var tokens = Assert.NotNull(await exchange.JsonAsync());
            Assert.Equal("Bearer", tokens.GetProperty("token_type").GetString());
            Assert.False(string.IsNullOrWhiteSpace(tokens.GetProperty("access_token").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(tokens.GetProperty("refresh_token").GetString()));
            var idToken = tokens.GetProperty("id_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(idToken));
            await ValidateIdentityTokenAsync(api, origin, idToken, nonce);

            var replay = await api.PostAsync(tokenUrl, new() { Form = grant, MaxRedirects = 0 });
            Assert.Equal(400, replay.Status);
            Assert.Equal("invalid_grant", Assert.NotNull(await replay.JsonAsync()).GetProperty("error").GetString());

            Assert.Equal(0, Volatile.Read(ref browserTokenRequests));
            await AssertEmptyBrowserStorageAsync(page);
            var cookies = await context.CookiesAsync();
            Assert.Equal(3, cookies.Count);
            Assert.Contains(cookies, cookie => cookie.Name.StartsWith("__Host-g1.flow.", StringComparison.Ordinal));
            Assert.Contains(cookies, cookie => cookie.Name == "__Host-g1.antiforgery");
            Assert.Contains(cookies, cookie => cookie.Name == "__Host-g1.session");
            Assert.All(cookies, cookie => Assert.True(cookie.Secure && cookie.HttpOnly));
        }

        private static async Task ValidateIdentityTokenAsync(IAPIRequestContext api, Uri origin, string token, string nonce)
        {
            var discovery = await api.GetAsync(new Uri(origin, "/.well-known/openid-configuration").AbsoluteUri);
            Assert.Equal(200, discovery.Status);
            var metadata = Assert.NotNull(await discovery.JsonAsync());
            Assert.Equal(origin.AbsoluteUri, metadata.GetProperty("issuer").GetString());
            var jwksUri = new Uri(metadata.GetProperty("jwks_uri").GetString()!, UriKind.Absolute);
            Assert.Equal(origin.GetLeftPart(UriPartial.Authority), jwksUri.GetLeftPart(UriPartial.Authority));
            var jwks = await api.GetAsync(jwksUri.AbsoluteUri, new() { MaxRedirects = 0 });
            Assert.Equal(200, jwks.Status);

            var handler = new JsonWebTokenHandler();
            var validation = await handler.ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidAudience = ClientId,
                ValidIssuer = origin.AbsoluteUri,
                IssuerSigningKeys = new JsonWebKeySet(await jwks.TextAsync()).GetSigningKeys(),
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
            });
            Assert.True(validation.IsValid, "El ID token no superó la validación con el JWKS del proveedor.");
            var identity = Assert.IsType<JsonWebToken>(validation.SecurityToken);
            Assert.Equal(nonce, identity.GetClaim("nonce").Value);
            Assert.Equal("usr_coach_ana", identity.Subject);
        }

        private static async Task AssertEmptyBrowserStorageAsync(IPage page)
        {
            Assert.Equal(0, await page.EvaluateAsync<int>("() => localStorage.length"));
            Assert.Equal(0, await page.EvaluateAsync<int>("() => sessionStorage.length"));
            Assert.Empty(await page.EvaluateAsync<string>("() => document.cookie"));
        }
    }
}
