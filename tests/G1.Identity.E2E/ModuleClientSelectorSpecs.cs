using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace G1.Identity.E2E
{
    /// <summary>
    /// Comprueba que el selector reenvía los clientes públicos del contrato 2.0.0
    /// sin asumir un cliente único y sin solicitar refresh tokens.
    /// </summary>
    /// <remarks>
    /// El host de pruebas no implementa el proveedor OAuth 2.0. La prueba acredita
    /// la configuración del selector y del POST nativo; el flujo real de
    /// autorización y canje queda pendiente del runtime 2.0.0 de DEV2.
    /// </remarks>
    [Collection(nameof(SelectorBrowserCollection))]
    public sealed class ModuleClientSelectorSpecs(SelectorBrowserFixture browser)
    {
        /// <summary>
        /// Comprueba que el stub no compite con una ruta GET/POST ya registrada.
        /// </summary>
        [Fact(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        public async Task ExistingAuthorizationRouteHandlesGetWithoutCompetingWithStub()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var app = builder.Build();
            app.MapMethods(SelectorHostFixture.AuthorizePath, [HttpMethods.Get, HttpMethods.Post],
                () => Results.Text("registered-route"));
            Assert.False(SelectorHostFixture.MapAuthorizeStubWhenMissing(app));
            await app.StartAsync(cancellationToken);

            await using var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            var url = new Uri(new Uri(app.Urls.Single()), SelectorHostFixture.AuthorizePath);
            var response = await page.GotoAsync(url.AbsoluteUri);
            Assert.NotNull(response);
            Assert.Equal(200, response.Status);
            Assert.Equal("registered-route", await response.TextAsync());
        }

        /// <summary>
        /// Comprueba que el <c>request_uri</c> del fixture referencia el request token por su
        /// <c>ReferenceId</c> y no por el id interno de la entidad.
        /// </summary>
        /// <remarks>
        /// Un host que resuelva el selector sin el respaldo <c>FindByIdAsync</c> rechaza el id
        /// interno. La regresión falla si el fixture vuelve a construirlo de esa forma.
        /// </remarks>
        [Fact(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        public async Task HostedSelectorRequestUriResolvesByReferenceId()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new SelectorHostFixture();
            await host.StartAsync(cancellationToken);
            var (url, _) = await host.PrepareSelectionAsync(cancellationToken);
            var requestUri = QueryHelpers.ParseQuery(new Uri(url).Query)["requestUri"].ToString();

            Assert.False(string.IsNullOrWhiteSpace(requestUri));
            Assert.True(await host.RequestUriReferencesRequestTokenAsync(requestUri, cancellationToken));
        }

        /// <summary>
        /// Recorre la selección con cada cliente web acordado y comprueba que el
        /// identificador recibido del host se conserva hasta la autorización.
        /// </summary>
        /// <param name="clientId">Cliente público acordado en G1.md v1.1.</param>
        [Theory(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        [InlineData("g2-web")]
        [InlineData("g3-web")]
        [InlineData("g4-web")]
        public async Task HostedSelectorForwardsEachPublicModuleClient(string clientId)
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new SelectorHostFixture();
            await host.StartAsync(cancellationToken);
            var (url, flowCookie) = await host.PrepareSelectionAsync(cancellationToken, clientId);
            await using var context = await browser.NewContextAsync(ignoreHttpsErrors: true);
            var page = await context.NewPageAsync();
            var tokenRequests = new ConcurrentQueue<string>();
            page.Request += (_, request) =>
            {
                if (new Uri(request.Url).AbsolutePath == "/connect/token")
                {
                    tokenRequests.Enqueue(request.Url);
                }
            };

            await context.AddCookiesAsync([flowCookie]);
            var rendered = await page.GotoAsync(url);
            Assert.Equal(200, rendered?.Status);
            var selector = page.GetByRole(AriaRole.Combobox);
            await Expect(selector).ToBeVisibleAsync();
            await selector.SelectOptionAsync(SelectorBrowserFixture.PersonaKey);
            await AssertEmptyWebStorageAsync(page);

            // La navegación se acredita cuando el navegador emite la petición, sin exigir que
            // el host de autorización la complete. Aun así se comprueba que el destino no
            // responde 5xx: un 500 del request token sintético rompía la navegación en Firefox.
            var authorizeNavigation = page.WaitForRequestAsync(request =>
                request.Method == "GET"
                && new Uri(request.Url).AbsolutePath == SelectorHostFixture.AuthorizePath);
            var authorizeResponseTask = page.WaitForResponseAsync(candidate =>
                new Uri(candidate.Url).AbsolutePath == SelectorHostFixture.AuthorizePath);
            var response = await page.RunAndWaitForResponseAsync(
                () => page.GetByRole(AriaRole.Button, new() { Name = "Continuar", Exact = true }).ClickAsync(),
                candidate => candidate.Request.Method == "POST"
                    && new Uri(candidate.Url).AbsolutePath == SelectorHostFixture.SelectorPath);

            Assert.Equal(303, response.Status);
            var fields = QueryHelpers.ParseQuery(response.Request.PostData);
            Assert.Equal(4, fields.Count);
            Assert.Equal(clientId, Assert.Single(fields["clientId"]));
            Assert.DoesNotContain("offline_access", response.Request.PostData, StringComparison.Ordinal);
            Assert.DoesNotContain("refresh_token", response.Request.PostData, StringComparison.Ordinal);

            // Basta con que el navegador emita la navegación: el host de autorización real
            // pertenece a DEV1/DEV2 y su runtime 2.0.0 todavía no se acepta.
            var authorizeRequest = await authorizeNavigation;
            Assert.Equal(SelectorHostFixture.AuthorizePath, new Uri(authorizeRequest.Url).AbsolutePath);
            var authorizeResponse = await authorizeResponseTask;
            Assert.NotNull(authorizeResponse);
            Assert.NotEqual(500, authorizeResponse.Status);
            var redirected = response.Request.RedirectedTo;
            Assert.NotNull(redirected);
            Assert.Equal("GET", redirected.Method);
            Assert.Equal("/connect/authorize", new Uri(redirected.Url).AbsolutePath);
            var query = QueryHelpers.ParseQuery(new Uri(redirected.Url).Query);
            Assert.Equal(clientId, Assert.Single(query["client_id"]));
            Assert.DoesNotContain("offline_access", redirected.Url, StringComparison.Ordinal);
            Assert.DoesNotContain("refresh_token", redirected.Url, StringComparison.Ordinal);

            Assert.Empty(tokenRequests);
            if (host.UsesAuthorizeStub)
            {
                // Solo el stub del fixture deja un documento propio tras el 303. Con el host
                // OAuth real el destino pertenece a DEV1/DEV2 y no se evalúa aquí.
                await page.WaitForURLAsync($"**{SelectorHostFixture.AuthorizePath}?*");
                await AssertEmptyWebStorageAsync(page);
            }
        }

        private static async Task AssertEmptyWebStorageAsync(IPage page)
        {
            Assert.Equal(0, await page.EvaluateAsync<int>("() => localStorage.length"));
            Assert.Equal(0, await page.EvaluateAsync<int>("() => sessionStorage.length"));
        }
    }
}
