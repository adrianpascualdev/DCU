using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
        private const string MeOriginVariable = "G1_ME_ORIGIN";
        private const string MePath = "/api/v1/identity/me";
        private const string LogoutPath = "/api/v1/identity/logout";
        private const string ClientId = "cli_mock_spa";
        private const string Callback = "https://localhost:3000/callback";
        private const string PostLogoutRedirect = "https://localhost:3000/";
        private const string SessionCookie = "__Host-g1.session";
        private const string DedicatedSessionCookie = "__Host-g1.api-session";
        private const string EnableInstructions = "Arranca el proveedor OAuth real y configura G1_OIDC_ORIGIN y G1_RUN_SELECTOR_E2E=1.";
        private const string MeEnableInstructions = "Arranca el proveedor OAuth real y el host con /me, y configura G1_OIDC_ORIGIN, G1_ME_ORIGIN y G1_RUN_SELECTOR_E2E=1.";

        /// <summary>
        /// Indica si se ha solicitado una prueba con el proveedor externo de desarrollo.
        /// </summary>
        public static bool IsEnabled =>
            SelectorBrowserFixture.IsEnabled && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(OriginVariable));

        /// <summary>
        /// Indica si además hay un host configurado que monta <c>/me</c> y comparte el almacén de sesiones.
        /// </summary>
        public static bool IsMeEnabled =>
            IsEnabled && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MeOriginVariable));

        /// <summary>
        /// Completa la navegación y canjea el código desde el arnés del cliente.
        /// </summary>
        [Fact(SkipType = typeof(AuthorizationFlowSpecs), SkipUnless = nameof(IsEnabled),
            Skip = EnableInstructions)]
        public async Task HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage()
        {
            var origin = GetOrigin();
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

            var issued = await SignInAsync(context, page, origin);
            var replay = await context.APIRequest.PostAsync(new Uri(origin, "/connect/token").AbsoluteUri,
                new() { Form = issued.Grant, MaxRedirects = 0 });
            await AssertInvalidGrantAsync(replay);

            Assert.Equal(0, Volatile.Read(ref browserTokenRequests));
            await AssertEmptyBrowserStorageAsync(page);
            var cookies = await context.CookiesAsync();
            Assert.Equal(4, cookies.Count);
            Assert.Contains(cookies, cookie => cookie.Name.StartsWith("__Host-g1.flow.", StringComparison.Ordinal));
            Assert.Contains(cookies, cookie => cookie.Name == "__Host-g1.antiforgery");
            Assert.Contains(cookies, cookie => cookie.Name == SessionCookie);
            Assert.Contains(cookies, cookie => cookie.Name == DedicatedSessionCookie);
            Assert.All(cookies, cookie => Assert.True(cookie.Secure && cookie.HttpOnly));
        }

        /// <summary>
        /// Comprueba que la rotación emite un sucesor y que el refresh anterior no se puede volver a usar.
        /// </summary>
        [Fact(SkipType = typeof(AuthorizationFlowSpecs), SkipUnless = nameof(IsEnabled), Skip = EnableInstructions)]
        public async Task RefreshRotationRejectsPreviousToken()
        {
            var origin = GetOrigin();
            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var issued = await SignInAsync(context, page, origin);
            var api = context.APIRequest;

            var renewal = await RenewAsync(api, origin, issued.RefreshToken);
            Assert.Equal(200, renewal.Status);
            var renewed = Assert.NotNull(await renewal.JsonAsync());
            var successor = renewed.GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(successor));
            Assert.True(successor != issued.RefreshToken, "El proveedor debe emitir un refresh token distinto al rotar.");

            // La reutilización puede invalidar otros tokens de la misma autorización.
            await AssertInvalidGrantAsync(await RenewAsync(api, origin, issued.RefreshToken));
            await AssertEmptyBrowserStorageAsync(page);
        }

        /// <summary>
        /// Revoca un refresh recién emitido y comprueba que ya no se puede canjear.
        /// </summary>
        [Fact(SkipType = typeof(AuthorizationFlowSpecs), SkipUnless = nameof(IsEnabled), Skip = EnableInstructions)]
        public async Task RevocationRejectsActiveRefreshToken()
        {
            var origin = GetOrigin();
            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var issued = await SignInAsync(context, page, origin);
            var api = context.APIRequest;
            var form = api.CreateFormData();
            form.Set("client_id", ClientId);
            form.Set("token", issued.RefreshToken);
            form.Set("token_type_hint", "refresh_token");

            var revocation = await api.PostAsync(new Uri(origin, "/connect/revoke").AbsoluteUri,
                new() { Form = form, MaxRedirects = 0 });
            Assert.Equal(200, revocation.Status);
            await AssertInvalidGrantAsync(await RenewAsync(api, origin, issued.RefreshToken));
            await AssertEmptyBrowserStorageAsync(page);
            var body = await revocation.BodyAsync();
            Assert.True(body.Length == 0, $"POST /connect/revoke debe devolver un cuerpo vacío; devolvió {body.Length} bytes.");
        }

        /// <summary>
        /// Confirma el cierre de una sesión y comprueba la respuesta, la cookie y el refresh.
        /// </summary>
        [Theory(SkipType = typeof(AuthorizationFlowSpecs), SkipUnless = nameof(IsEnabled), Skip = EnableInstructions)]
        [InlineData(true)]
        [InlineData(false)]
        public async Task LogoutClearsSessionAndRejectsRefreshToken(bool redirectAfterLogout)
        {
            const string oidcLogoutPath = "/connect/logout";
            var origin = GetOrigin();
            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var issued = await SignInAsync(context, page, origin);
            await AssertEmptyBrowserStorageAsync(page);
            Assert.Contains(await context.CookiesAsync(), cookie => cookie.Name == SessionCookie);
            var sessionId = new JsonWebToken(issued.IdToken).GetClaim("sid").Value;
            Assert.False(string.IsNullOrWhiteSpace(sessionId));

            var api = context.APIRequest;
            var logoutUrl = new Uri(origin, oidcLogoutPath).AbsoluteUri;
            var state = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
            var confirmationUrl = redirectAfterLogout
                ? QueryHelpers.AddQueryString(logoutUrl, new Dictionary<string, string?>
                {
                    ["client_id"] = ClientId,
                    ["id_token_hint"] = issued.IdToken,
                    ["post_logout_redirect_uri"] = PostLogoutRedirect,
                    ["state"] = state,
                })
                : logoutUrl;
            IResponse? confirmation;
            try
            {
                confirmation = await page.GotoAsync(confirmationUrl);
            }
            catch (PlaywrightException)
            {
                // El registro de navegación puede incluir el ID token de la consulta.
                throw new InvalidOperationException("Falló la navegación al formulario de confirmación de logout OIDC.");
            }

            Assert.NotNull(confirmation);
            Assert.Equal(200, confirmation.Status);
            Assert.Equal(logoutUrl, new Uri(confirmation.Url).GetLeftPart(UriPartial.Path));
            Assert.Contains(await context.CookiesAsync(), cookie => cookie.Name == SessionCookie);

            var form = page.Locator($"form[method=post][action='{oidcLogoutPath}']");
            var confirmationId = await form.Locator("input[type=hidden][name=confirmationId]").InputValueAsync();
            var antiforgery = await form.Locator("input[type=hidden][name=__RequestVerificationToken]").InputValueAsync();
            Assert.False(string.IsNullOrWhiteSpace(confirmationId));
            Assert.False(string.IsNullOrWhiteSpace(antiforgery));
            Assert.Equal(0, await form.Locator(
                "[name=request_uri], [name=id_token_hint], [name=post_logout_redirect_uri], [name=state]").CountAsync());
            var sessions = form.Locator("select[name=sessionId]");
            if (await sessions.CountAsync() > 0)
            {
                await sessions.SelectOptionAsync(sessionId);
            }

            Assert.Equal(sessionId, await form.Locator("[name=sessionId]").InputValueAsync());
            // El GET no revoca la sesión: se comprueba canjeando el refresh antes de confirmar.
            var renewal = await RenewAsync(api, origin, issued.RefreshToken);
            Assert.Equal(200, renewal.Status);
            var activeRefresh = Assert.NotNull(await renewal.JsonAsync()).GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(activeRefresh));
            Assert.True(activeRefresh != issued.RefreshToken, "El refresh debe rotar antes de la confirmación.");

            var fields = api.CreateFormData();
            fields.Set("confirmationId", confirmationId);
            fields.Set("sessionId", sessionId);
            var rejected = await api.PostAsync(logoutUrl, new() { Form = fields, MaxRedirects = 0 });
            Assert.Equal(400, rejected.Status);

            fields.Set("__RequestVerificationToken", antiforgery);
            var logout = await api.PostAsync(logoutUrl, new() { Form = fields, MaxRedirects = 0 });
            Assert.Equal(redirectAfterLogout ? 302 : 204, logout.Status);
            if (redirectAfterLogout)
            {
                Assert.True(logout.Headers.TryGetValue("location", out var location),
                    "Falta Location en la respuesta de logout del proveedor.");
                var redirect = new Uri(origin, location);
                Assert.Equal(PostLogoutRedirect, redirect.GetLeftPart(UriPartial.Path));
                var query = QueryHelpers.ParseQuery(redirect.Query);
                Assert.False(query.ContainsKey("error"));
                Assert.Equal(state, Assert.Single(query["state"]));
            }
            else
            {
                Assert.False(logout.Headers.ContainsKey("location"));
                Assert.Empty(await logout.BodyAsync());
            }

            Assert.DoesNotContain(await context.CookiesAsync(), cookie => cookie.Name == SessionCookie);
            Assert.DoesNotContain(await context.CookiesAsync(), cookie => cookie.Name == DedicatedSessionCookie);
            await AssertInvalidGrantAsync(await RenewAsync(api, origin, activeRefresh!));
            await AssertEmptyBrowserStorageAsync(page);
        }

        /// <summary>
        /// Comprueba con un access token real que <c>/me</c> devuelve la identidad y la sesión,
        /// y que el logout de la API invalida esa sesión para el mismo token.
        /// </summary>
        [Fact(SkipType = typeof(AuthorizationFlowSpecs), SkipUnless = nameof(IsMeEnabled),
            Skip = MeEnableInstructions)]
        public async Task HostedSelectorAccessTokenReadsCurrentIdentityAndRejectsRevokedSession()
        {
            var origin = GetOrigin();
            var meOrigin = GetMeOrigin();
            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var issued = await SignInAsync(context, page, origin);
            await AssertEmptyBrowserStorageAsync(page);

            // Contexto sin cookies: garantiza que /me y el logout usan solo el Bearer.
            await using var apiContext = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var api = apiContext.APIRequest;
            var meUrl = new Uri(meOrigin, MePath).AbsoluteUri;
            var anonymous = await api.GetAsync(meUrl, new() { MaxRedirects = 0 });
            Assert.True(anonymous.Status != 404,
                $"GET {MePath} devolvió 404; el host de G1_ME_ORIGIN no monta el endpoint.");
            Assert.Equal(401, anonymous.Status);
            AssertNoStore(anonymous);
            var anonymousProblem = Assert.NotNull(await anonymous.JsonAsync());
            Assert.Equal("identity.session.required", anonymousProblem.GetProperty("code").GetString());

            var authenticated = await SendBearerAsync(apiContext, meUrl, "GET", issued.AccessToken);
            Assert.True(authenticated.Status != 404,
                $"GET {MePath} devolvió 404; el host de G1_ME_ORIGIN no monta el endpoint.");
            Assert.Equal(200, authenticated.Status);
            AssertNoStore(authenticated);
            var identity = Assert.NotNull(await authenticated.JsonAsync());
            Assert.Equal("usr_coach_ana", identity.GetProperty("userId").GetString());
            var sessionId = identity.GetProperty("sessionId").GetString();
            Assert.StartsWith("ses_", sessionId);
            var authenticatedAt = identity.GetProperty("authenticatedAt").GetDateTimeOffset();
            var expiresAt = identity.GetProperty("expiresAt").GetDateTimeOffset();
            Assert.True(expiresAt > authenticatedAt,
                "expiresAt debe ser posterior a authenticatedAt.");

            var logout = await SendBearerAsync(apiContext, new Uri(meOrigin, LogoutPath).AbsoluteUri,
                "POST", issued.AccessToken);
            Assert.Equal(204, logout.Status);

            var revoked = await SendBearerAsync(apiContext, meUrl, "GET", issued.AccessToken);
            Assert.Equal(401, revoked.Status);
            AssertNoStore(revoked);
            var revokedProblem = Assert.NotNull(await revoked.JsonAsync());
            Assert.Equal("identity.session.invalid", revokedProblem.GetProperty("code").GetString());

            await AssertEmptyBrowserStorageAsync(page);
        }

        private static Uri GetOrigin()
        {
            var origin = new Uri(Environment.GetEnvironmentVariable(OriginVariable)!, UriKind.Absolute);
            Assert.True(origin.IsLoopback && origin.Scheme == "https" && origin.AbsolutePath == "/"
                && origin.Query.Length == 0 && origin.Fragment.Length == 0 && origin.UserInfo.Length == 0,
                "G1_OIDC_ORIGIN debe ser un origen HTTPS de loopback.");
            return origin;
        }

        private static Uri GetMeOrigin()
        {
            const string scheme = "https://";
            var value = Environment.GetEnvironmentVariable(MeOriginVariable)!.Trim();
            // Comprueba la entrada antes de que Uri normalice una ruta como /a/.. a /.
            Assert.True(value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)
                && value[scheme.Length..].TrimEnd('/').IndexOfAny(['/', '\\', '?', '#', '@']) < 0
                && !value.EndsWith("//", StringComparison.Ordinal),
                "G1_ME_ORIGIN debe ser un origen HTTPS de loopback sin ruta, query, fragmento ni userinfo.");
            Assert.True(Uri.TryCreate(value, UriKind.Absolute, out var origin) && origin.IsLoopback,
                "G1_ME_ORIGIN debe ser un origen HTTPS de loopback válido.");
            return origin!;
        }

        private static void AssertNoStore(IAPIResponse response)
        {
            Assert.True(response.Headers.TryGetValue("cache-control", out var value),
                "Falta Cache-Control en la respuesta.");
            Assert.Equal("no-store", value);
        }

        private static async Task<IAPIResponse> SendBearerAsync(
            IBrowserContext context, string url, string method, string accessToken)
        {
            // Una respuesta anterior podría haber enviado Set-Cookie.
            await context.ClearCookiesAsync();
            try
            {
                return await context.APIRequest.FetchAsync(url, new()
                {
                    Method = method,
                    Headers = new Dictionary<string, string> { ["Authorization"] = $"Bearer {accessToken}" },
                    MaxRedirects = 0,
                });
            }
            catch (PlaywrightException)
            {
                // El registro de llamada de Playwright puede incluir las cabeceras enviadas.
                throw new InvalidOperationException($"Falló la petición {method} {url} al host de G1_ME_ORIGIN.");
            }
        }

        private static async Task<(IFormData Grant, string AccessToken, string RefreshToken, string IdToken)> SignInAsync(
            IBrowserContext context, IPage page, Uri origin)
        {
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
            // La respuesta ya se ha recibido. Se consulta la URL en lugar de usar WaitForURLAsync, que espera además
            // un evento de navegación y se queda bloqueado si ya se disparó.
            await Assertions.Expect(page).ToHaveURLAsync(
                new Regex($"^{Regex.Escape(Callback)}\\?"),
                new() { Timeout = 30_000 });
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
            var accessToken = tokens.GetProperty("access_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(accessToken));
            var refreshToken = tokens.GetProperty("refresh_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(refreshToken));
            var idToken = tokens.GetProperty("id_token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(idToken));
            await ValidateIdentityTokenAsync(api, origin, idToken, nonce);
            return (grant, accessToken!, refreshToken!, idToken!);
        }

        private static Task<IAPIResponse> RenewAsync(IAPIRequestContext api, Uri origin, string refreshToken)
        {
            var form = api.CreateFormData();
            form.Set("client_id", ClientId);
            form.Set("grant_type", "refresh_token");
            form.Set("refresh_token", refreshToken);
            return api.PostAsync(new Uri(origin, "/connect/token").AbsoluteUri, new() { Form = form, MaxRedirects = 0 });
        }

        private static async Task AssertInvalidGrantAsync(IAPIResponse response)
        {
            Assert.Equal(400, response.Status);
            Assert.Equal("invalid_grant", Assert.NotNull(await response.JsonAsync()).GetProperty("error").GetString());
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
