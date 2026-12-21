using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;

namespace G1.Identity.Mock.Accounts
{
    /// <summary>HTML accesible de las páginas de cuenta. Funciona sin JavaScript y codifica todos los valores.</summary>
    internal static class AccountPages
    {
        internal const string Styles = """
            :root { color-scheme: light dark; --accent: #0b5cad; --on-accent: #fff; --danger: #b3261e; --border: #767b84; --background: #fff; --text: #1a1c1f; }
            @media (prefers-color-scheme: dark) { :root { --accent: #8abfff; --on-accent: #06203d; --danger: #ffb4ab; --border: #a0a5ae; --background: #15181c; --text: #eceef1; } }
            body { font-family: system-ui, sans-serif; line-height: 1.5; margin: 0; background: var(--background); color: var(--text); }
            main { max-width: 26rem; margin: 0 auto; padding: 2rem 1rem; }
            .field { margin: 0 0 1rem; }
            label { display: block; font-weight: 600; }
            .check label { display: inline; font-weight: 400; }
            input:not([type=checkbox]) { box-sizing: border-box; width: 100%; font: inherit; padding: .6rem; border: 1px solid var(--border); border-radius: .375rem; background: var(--background); color: var(--text); }
            button { width: 100%; font: inherit; font-weight: 600; padding: .7rem; border: 0; border-radius: .375rem; background: var(--accent); color: var(--on-accent); cursor: pointer; }
            a { color: var(--accent); }
            .hint { font-size: .9rem; margin: .25rem 0 0; }
            .errors { border: 2px solid var(--danger); color: var(--danger); border-radius: .375rem; padding: .75rem 1rem; margin-bottom: 1rem; }
            .errors ul { margin: 0; padding: 0; list-style: none; }
            :focus-visible { outline: 3px solid var(--accent); outline-offset: 2px; }
            """;

        internal static string Encode(string? value) => HtmlEncoder.Default.Encode(value ?? string.Empty);

        internal static string Input(
            string name, string label, string type, string autocomplete, string? value = null, string? hint = null)
        {
            var described = hint is null ? string.Empty : $" aria-describedby=\"{name}-hint\"";
            var hintHtml = hint is null ? string.Empty : $"<p class=\"hint\" id=\"{name}-hint\">{Encode(hint)}</p>";
            return $"<div class=\"field\"><label for=\"{name}\">{Encode(label)}</label>"
                + $"<input id=\"{name}\" name=\"{name}\" type=\"{type}\" autocomplete=\"{autocomplete}\""
                + $" value=\"{Encode(value)}\" required{described}>{hintHtml}</div>";
        }

        internal static string Hidden(string name, string? value) =>
            $"<input type=\"hidden\" name=\"{name}\" value=\"{Encode(value)}\">";

        internal static string Form(string action, AntiforgeryTokenSet tokens, string fields, string button) =>
            $"<form method=\"post\" action=\"{Encode(action)}\">{Hidden(tokens.FormFieldName, tokens.RequestToken)}"
            + $"{fields}<button type=\"submit\">{Encode(button)}</button></form>";

        internal static string Page(string title, string body, IReadOnlyCollection<string>? errors = null)
        {
            var hasErrors = errors is { Count: > 0 };
            var html = new StringBuilder("<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\">")
                .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
                .Append(Encode(hasErrors ? $"Error: {title}" : title))
                .Append("</title><link rel=\"stylesheet\" href=\"").Append(AccountEndpoints.StylesPath)
                .Append("\"></head><body><main><h1>").Append(Encode(title)).Append("</h1>");
            if (hasErrors)
            {
                html.Append("<div class=\"errors\" role=\"alert\"><ul>");
                foreach (var error in errors!)
                {
                    html.Append("<li>").Append(Encode(error)).Append("</li>");
                }

                html.Append("</ul></div>");
            }

            return html.Append(body).Append("</main></body></html>").ToString();
        }
    }
}
