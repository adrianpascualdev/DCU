using System.Collections.Concurrent;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace G1.Identity.E2E
{
    /// <summary>
    /// Comprueba en Chromium la carga y el consumo del catálogo del selector.
    /// </summary>
    [Collection(nameof(SelectorBrowserCollection))]
    public sealed class SelectorMessageSpecs(SelectorBrowserFixture browser)
    {
        /// <summary>
        /// Comprueba que React muestra los valores del catálogo y trata la confirmación como texto.
        /// </summary>
        [Fact(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        public async Task SelectorRendersCatalogMessagesAndInterpolatesPersonaName()
        {
            await using var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            var catalog = ReadCatalog();
            Value(catalog, "heading").Value = "Personas ficticias disponibles";
            Value(catalog, "personaLabel").Value = "Elige la persona ficticia";
            Value(catalog, "previewConfirmation").Value = "Has elegido <b>{name}</b>.";
            await ServeCatalogAsync(page, catalog);

            await page.GotoAsync(browser.DevelopmentUrl);
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Personas ficticias disponibles" })).ToBeVisibleAsync();
            var selector = page.GetByRole(AriaRole.Combobox, new() { Name = "Elige la persona ficticia" });
            await selector.SelectOptionAsync(SelectorBrowserFixture.PersonaKey);
            await page.GetByRole(AriaRole.Button, new() { Name = "Probar selección" }).ClickAsync();

            var confirmation = page.GetByRole(AriaRole.Status).Filter(new() { HasTextString = "Has elegido" });
            await Expect(confirmation).ToHaveTextAsync($"Has elegido <b>{SelectorBrowserFixture.PersonaName}</b>.");
            await Expect(confirmation.Locator("b")).ToHaveCountAsync(0);
        }

        /// <summary>
        /// Comprueba que un catálogo inválido impide iniciar el selector y separa el diagnóstico del aviso visible.
        /// </summary>
        [Theory(SkipType = typeof(SelectorBrowserFixture), SkipUnless = nameof(SelectorBrowserFixture.IsEnabled),
            Skip = SelectorBrowserFixture.EnableInstructions)]
        [InlineData("missing", "falta la clave «personaLabel»")]
        [InlineData("empty", "valor vacío para «personaLabel»")]
        [InlineData("duplicate", "clave duplicada «personaLabel»")]
        [InlineData("placeholder", "«previewConfirmation» requiere el marcador {name}")]
        public async Task InvalidCatalogShowsGenericErrorAndLogsDiagnostic(string mutation, string diagnostic)
        {
            await using var context = await browser.NewContextAsync();
            var page = await context.NewPageAsync();
            var messages = new ConcurrentQueue<IConsoleMessage>();
            page.Console += (_, message) =>
            {
                if (message.Type == "error")
                {
                    messages.Enqueue(message);
                }
            };

            var catalog = ReadCatalog();
            var label = Value(catalog, "personaLabel");
            switch (mutation)
            {
                case "missing":
                    label.Parent!.Remove();
                    break;
                case "empty":
                    label.Value = " \t ";
                    break;
                case "duplicate":
                    catalog.Root!.Add(new XElement(label.Parent!));
                    break;
                case "placeholder":
                    Value(catalog, "previewConfirmation").Value = "Se confirmó la selección.";
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mutation));
            }

            await ServeCatalogAsync(page, catalog);
            await page.GotoAsync(browser.DevelopmentUrl);
            await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("No se pudo cargar el selector de personas.");
            await Expect(page.GetByRole(AriaRole.Combobox)).ToHaveCountAsync(0);

            var errors = new List<string>();
            foreach (var message in messages)
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(message.Text))
                {
                    parts.Add(message.Text);
                }

                foreach (var argument in message.Args)
                {
                    var value = await argument.EvaluateAsync<string>(
                        "value => value instanceof Error ? value.message : String(value)");
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        parts.Add(value);
                    }
                }

                errors.Add(string.Join(" ", parts));
            }

            Assert.Contains(errors, error => error.Contains(
                $"SelectorMessages.resx: {diagnostic}", StringComparison.Ordinal));
        }

        private static XDocument ReadCatalog() => XDocument.Load(Path.Combine(
            SelectorBrowserFixture.FindRepository(),
            "src", "G1.Identity.Mock.Ui", "src", "localization", "SelectorMessages.resx"));

        private static XElement Value(XDocument catalog, string key) =>
            catalog.Root!.Elements("data").Single(entry => (string?)entry.Attribute("name") == key).Element("value")!;

        private static Task ServeCatalogAsync(IPage page, XDocument catalog) =>
            page.RouteAsync("**/src/localization/SelectorMessages.resx?*", route => route.FulfillAsync(new()
            {
                ContentType = "text/javascript",
                Body = $"export default {JsonSerializer.Serialize(catalog.ToString())};",
            }));
    }
}
