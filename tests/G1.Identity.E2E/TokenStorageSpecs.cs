using System.Collections.Concurrent;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace G1.Identity.E2E
{
    /// <summary>
    /// Comprueba el almacenamiento del selector aislado y la entrega al host.
    /// </summary>
    [Collection(nameof(SelectorBrowserCollection))]
    public sealed class TokenStorageSpecs(SelectorBrowserFixture browser)
    {
        /// <summary>
        /// Comprueba el almacenamiento antes y después de confirmar una persona en la demo.
        /// </summary>
        [Fact(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        public async Task DevelopmentSelectionDoesNotStoreTokensOrCallOidc()
        {
            await using var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            var oidcRequests = RecordOidcRequests(page);
            await page.GotoAsync(browser.DevelopmentUrl);
            var selector = page.GetByRole(AriaRole.Combobox);
            await Expect(selector).ToBeVisibleAsync();
            await AssertNoClientStorageAsync(page, context);

            await selector.SelectOptionAsync(SelectorBrowserFixture.PersonaKey);
            await AssertNoClientStorageAsync(page, context);
            await page.GetByRole(AriaRole.Button, new() { Name = "Probar selección" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasTextString = "Selección de prueba:" }))
                .ToHaveTextAsync($"Selección de prueba: {SelectorBrowserFixture.PersonaName}.");
            await AssertNoClientStorageAsync(page, context);
            Assert.Empty(oidcRequests);
        }

        /// <summary>
        /// Comprueba la selección en el build sin adaptador de autorización.
        /// </summary>
        [Fact(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        public async Task BuiltSelectorDoesNotContinueAuthorizationWhenCallbackIsMissing()
        {
            await using var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            var oidcRequests = RecordOidcRequests(page);
            await page.RouteAsync(SelectorBrowserFixture.PersonasRoute, route => SelectorBrowserFixture.FulfillPersonasAsync(route));
            await page.GotoAsync(browser.BuildUrl);
            var selector = page.GetByRole(AriaRole.Combobox);
            await Expect(selector).ToBeVisibleAsync();
            await AssertNoClientStorageAsync(page, context);

            await selector.SelectOptionAsync(SelectorBrowserFixture.PersonaKey);
            await Expect(selector).ToHaveValueAsync(SelectorBrowserFixture.PersonaKey);
            await Expect(selector).ToHaveAccessibleDescriptionAsync("Todavía no puedes continuar con la autorización desde este selector.");
            await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Continuar", Exact = true })).ToHaveCountAsync(0);
            await AssertNoClientStorageAsync(page, context);
            Assert.Empty(oidcRequests);
        }

        /// <summary>
        /// Comprueba el POST nativo contra el host para una persona activa y una bloqueada.
        /// </summary>
        [Theory(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        [InlineData(SelectorBrowserFixture.PersonaKey, 303)]
        [InlineData("user.locked", 403)]
        public async Task HostedSelectorPostsWithServerContextAndKeepsWebStorageEmpty(string personaKey, int expectedStatus)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new SelectorHostFixture();
            await host.StartAsync(cancellationToken);
            var (url, flowCookie) = await host.PrepareSelectionAsync(cancellationToken);
            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var oidcRequests = RecordOidcRequests(page);

            var unbound = await page.GotoAsync(url);
            Assert.Equal(400, unbound?.Status);

            await context.AddCookiesAsync([flowCookie]);
            var rendered = await page.GotoAsync(url);
            Assert.Equal(200, rendered?.Status);
            var root = page.Locator("#root");
            var requestUri = await root.GetAttributeAsync("data-request-uri");
            var antiforgery = await root.GetAttributeAsync("data-antiforgery");
            Assert.False(string.IsNullOrWhiteSpace(requestUri));
            Assert.False(string.IsNullOrWhiteSpace(antiforgery));

            var selector = page.GetByRole(AriaRole.Combobox);
            await selector.SelectOptionAsync(personaKey);
            await AssertEmptyWebStorageAsync(page);
            var before = await context.CookiesAsync();
            Assert.Equal(2, before.Count);
            Assert.Contains(before, cookie => cookie.Name == flowCookie.Name && cookie.HttpOnly && cookie.Secure);
            Assert.Contains(before, cookie => cookie.Name == "__Host-g1.antiforgery" && cookie.HttpOnly && cookie.Secure);

            var posts = new ConcurrentQueue<IRequest>();
            page.Request += (_, request) =>
            {
                if (request.Method == "POST")
                {
                    posts.Enqueue(request);
                }
            };
            var continueButton = page.GetByRole(AriaRole.Button, new() { Name = "Continuar", Exact = true });
            await selector.FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await Expect(continueButton).ToBeFocusedAsync();
            await continueButton.EvaluateAsync("""
                button => button.form.addEventListener(
                    'submit',
                    () => queueMicrotask(() => button.form.requestSubmit()),
                    { once: true })
                """);
            // La navegación se acredita cuando el navegador emite la petición. El host de
            // autorización pertenece a DEV1/DEV2 y su runtime 2.0.0 no se exige aquí.
            Task<IRequest>? authorizeNavigation = null;
            Task<IResponse>? authorizeResponseTask = null;
            if (expectedStatus == 303)
            {
                authorizeNavigation = page.WaitForRequestAsync(request =>
                    request.Method == "GET"
                    && new Uri(request.Url).AbsolutePath == SelectorHostFixture.AuthorizePath);
                authorizeResponseTask = page.WaitForResponseAsync(candidate =>
                    new Uri(candidate.Url).AbsolutePath == SelectorHostFixture.AuthorizePath);
            }

            var response = await page.RunAndWaitForResponseAsync(
                () => page.Keyboard.PressAsync("Enter"),
                candidate => candidate.Request.Method == "POST" && new Uri(candidate.Url).AbsolutePath == SelectorHostFixture.SelectorPath);
            Assert.Equal(expectedStatus, response.Status);
            var post = response.Request;
            Assert.True(post.IsNavigationRequest);
            var fields = QueryHelpers.ParseQuery(post.PostData);
            Assert.Equal(4, fields.Count);
            Assert.Equal(requestUri, Assert.Single(fields["requestUri"]));
            Assert.Equal(SelectorHostFixture.ClientId, Assert.Single(fields["clientId"]));
            Assert.Equal(personaKey, Assert.Single(fields["personaKey"]));
            Assert.Equal(antiforgery, Assert.Single(fields["__RequestVerificationToken"]));

            if (expectedStatus == 303)
            {
                var authorizeRequest = await authorizeNavigation!;
                Assert.Equal(SelectorHostFixture.AuthorizePath, new Uri(authorizeRequest.Url).AbsolutePath);
                var authorizeResponse = await authorizeResponseTask!;
                Assert.NotNull(authorizeResponse);
                Assert.NotEqual(500, authorizeResponse.Status);
                try
                {
                    // El stub del fixture completa la navegación. Un host OAuth real puede
                    // rechazar el request token del fixture; el destino no se evalúa aquí.
                    await page.WaitForURLAsync($"**{SelectorHostFixture.AuthorizePath}?*");
                }
                catch (PlaywrightException)
                {
                    // La petición ya se acreditó; solo se espera a que la navegación se asiente.
                }

                var redirected = post.RedirectedTo;
                Assert.NotNull(redirected);
                Assert.Equal("GET", redirected.Method);
                Assert.True(redirected.IsNavigationRequest);
                var query = QueryHelpers.ParseQuery(new Uri(redirected.Url).Query);
                Assert.Equal(2, query.Count);
                Assert.Equal(requestUri, Assert.Single(query["request_uri"]));
                Assert.Equal(SelectorHostFixture.ClientId, Assert.Single(query["client_id"]));
                Assert.Equal("/connect/authorize", Assert.Single(oidcRequests));
            }
            else
            {
                await page.WaitForURLAsync(new Uri(url).GetLeftPart(UriPartial.Path));
                Assert.Null(post.RedirectedTo);
                Assert.Empty(oidcRequests);
            }

            Assert.Single(posts);
            if (expectedStatus == 303)
            {
                // Se vuelve al origen del fixture para inspeccionar el almacenamiento sin
                // depender de que el host de autorización complete la navegación.
                await page.GotoAsync(new Uri(url).GetLeftPart(UriPartial.Path));
            }

            await AssertEmptyWebStorageAsync(page);
            var after = await context.CookiesAsync();
            Assert.Equal(expectedStatus == 303 ? 3 : 2, after.Count);
            if (expectedStatus == 303)
            {
                var session = Assert.Single(after, cookie => cookie.Name == "__Host-g1.session");
                Assert.True(session.HttpOnly);
                Assert.True(session.Secure);
            }
            else
            {
                Assert.DoesNotContain(after, cookie => cookie.Name == "__Host-g1.session");
            }
        }

        private static ConcurrentQueue<string> RecordOidcRequests(IPage page)
        {
            var requests = new ConcurrentQueue<string>();
            page.Request += (_, request) =>
            {
                var path = new Uri(request.Url).AbsolutePath;
                if (path is "/connect/authorize" or "/connect/token")
                {
                    requests.Enqueue(path);
                }
            };
            return requests;
        }

        private static async Task AssertNoClientStorageAsync(IPage page, IBrowserContext context)
        {
            await AssertEmptyWebStorageAsync(page);
            Assert.Empty(await context.CookiesAsync());
        }

        private static async Task AssertEmptyWebStorageAsync(IPage page)
        {
            Assert.Equal(0, await page.EvaluateAsync<int>("() => localStorage.length"));
            Assert.Equal(0, await page.EvaluateAsync<int>("() => sessionStorage.length"));
        }
    }
}
