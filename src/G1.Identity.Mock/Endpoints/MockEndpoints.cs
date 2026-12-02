using System.Net;
using System.Security.Cryptography;
using System.Text;
using G1.Identity.Client;
using G1.Identity.Client.Models;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Security;
using G1.Identity.Mock.Settings;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace G1.Identity.Mock.Endpoints;

/// <summary>
/// Endpoints exclusivos de desarrollo y pruebas: personas, reset y selector de personas.
/// Fuera de Development/Testing responden 404.
/// </summary>
internal static class MockEndpoints
{
    public const string ResetTokenHeader = "X-Mock-Reset-Token";
    private const string AuthorizePath = "/connect/authorize?";

    public static void MapMockEndpoints(this IEndpointRouteBuilder app)
    {
        var mock = app.MapGroup("/api/v1/identity/mock")
            .WithTags("Mock")
            .AddEndpointFilter(DevelopmentOnly);

        mock.MapGet("/personas", ListPersonas);
        mock.MapPost("/reset", Reset).DisableAntiforgery();

        var selector = app.MapGroup("/mock").AddEndpointFilter(DevelopmentOnly).ExcludeFromDescription();
        selector.MapGet("/login", RenderSelector);
        selector.MapPost("/login", SignInPersonaAsync);
    }

    private static IResult ListPersonas(HttpContext context, int? page, int? pageSize)
    {
        var pageNumber = page ?? 1;
        var size = pageSize ?? 20;
        if (pageNumber < 1 || size is < 1 or > 100)
        {
            return Results.Json(
                G1Problems.Create(context, StatusCodes.Status400BadRequest, G1ErrorCodes.RequestInvalid, "page debe ser mayor que 0 y pageSize estar entre 1 y 100."),
                statusCode: StatusCodes.Status400BadRequest,
                contentType: G1Problems.ContentType);
        }

        var items = Personas.All.Skip((pageNumber - 1) * size).Take(size).Select(persona => persona.ToContract()).ToList();
        return Results.Ok(new PersonaList(Personas.FixtureVersion, items, pageNumber, size, Personas.All.Count));
    }

    private static IResult Reset(HttpContext context, MockStore store, IOptions<MockOptions> options)
    {
        var expected = options.Value.ResetToken;
        if (!string.IsNullOrEmpty(expected))
        {
            var provided = context.Request.Headers[ResetTokenHeader].ToString();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected)))
            {
                return Results.Json(
                    G1Problems.Create(context, StatusCodes.Status401Unauthorized, G1ErrorCodes.SessionRequired, $"El reset requiere la cabecera {ResetTokenHeader}."),
                    statusCode: StatusCodes.Status401Unauthorized,
                    contentType: G1Problems.ContentType);
            }
        }

        store.Reset();
        return Results.NoContent();
    }

    private static IResult RenderSelector(HttpContext context, IAntiforgery antiforgery, string? returnUrl)
    {
        if (!IsAuthorizeReturnUrl(returnUrl))
        {
            return Results.BadRequest();
        }

        return Html(PersonaSelectorPage.Render(antiforgery.GetAndStoreTokens(context), returnUrl!, error: null), StatusCodes.Status200OK);
    }

    private static async Task<IResult> SignInPersonaAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        [FromForm] string? persona,
        [FromForm] string? returnUrl)
    {
        if (!IsAuthorizeReturnUrl(returnUrl))
        {
            return Results.BadRequest();
        }

        var selected = Personas.FindByKey(persona);
        if (selected is null || !selected.CanAuthenticate)
        {
            // Error genérico: no revela si la cuenta existe, está inactiva o bloqueada.
            return Html(
                PersonaSelectorPage.Render(antiforgery.GetAndStoreTokens(context), returnUrl!, "No se ha podido iniciar sesión con esa persona. Elige otra."),
                StatusCodes.Status401Unauthorized);
        }

        var query = QueryHelpers.ParseQuery(new Uri("http://localhost" + returnUrl).Query);
        await PersonaSignIn.SignInAsync(context, selected, query["client_id"].ToString());
        return Results.Redirect(returnUrl!);
    }

    private static bool IsAuthorizeReturnUrl(string? returnUrl) =>
        returnUrl is not null && returnUrl.StartsWith(AuthorizePath, StringComparison.Ordinal) && !returnUrl.Contains("//", StringComparison.Ordinal);

    private static IResult Html(string body, int status) =>
        Results.Content(body, "text/html; charset=utf-8", Encoding.UTF8, status);

    private static async ValueTask<object?> DevelopmentOnly(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var environment = context.HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        if (!environment.IsDevelopmentOrTesting())
        {
            return Results.Json(
                G1Problems.Create(context.HttpContext, StatusCodes.Status404NotFound, G1ErrorCodes.UserNotFound),
                statusCode: StatusCodes.Status404NotFound,
                contentType: G1Problems.ContentType);
        }

        return await next(context);
    }
}

/// <summary>
/// Selector accesible de personas ficticias (HTML servido por el propio mock, solo en desarrollo).
/// </summary>
internal static class PersonaSelectorPage
{
    public static string Render(AntiforgeryTokenSet tokens, string returnUrl, string? error)
    {
        var builder = new StringBuilder();
        builder.Append("""
            <!doctype html>
            <html lang="es">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Elegir persona · Mock de identidad G1</title>
            <style>
            :root { color-scheme: light dark; --accent: #0b5cad; --border: #8a8f98; --danger: #b3261e; --muted: #555b65; }
            @media (prefers-color-scheme: dark) { :root { --accent: #7cb4ff; --danger: #ffb4ab; --muted: #c3c7cf; } }
            body { font-family: system-ui, sans-serif; margin: 0; line-height: 1.5; }
            main { max-width: 52rem; margin: 0 auto; padding: 1.5rem; }
            .banner { border: 2px solid var(--accent); border-radius: .5rem; padding: .75rem 1rem; margin-bottom: 1.5rem; }
            .error { border: 2px solid var(--danger); color: var(--danger); border-radius: .5rem; padding: .75rem 1rem; margin-bottom: 1rem; }
            fieldset { border: 1px solid var(--border); border-radius: .5rem; padding: 1rem; }
            legend { font-weight: 600; padding: 0 .25rem; }
            ul { list-style: none; padding: 0; margin: 0; display: grid; gap: .5rem; }
            label { display: flex; gap: .75rem; align-items: flex-start; padding: .5rem; border-radius: .375rem; cursor: pointer; }
            label:hover { background: color-mix(in srgb, var(--accent) 10%, transparent); }
            input[type=radio] { margin-top: .35rem; width: 1.1rem; height: 1.1rem; }
            .meta { color: var(--muted); font-size: .9rem; }
            code { font-size: .9rem; }
            button { margin-top: 1rem; font: inherit; font-weight: 600; padding: .6rem 1.4rem; border-radius: .375rem; border: 2px solid var(--accent); background: var(--accent); color: #fff; cursor: pointer; }
            :focus-visible { outline: 3px solid var(--accent); outline-offset: 2px; }
            </style>
            </head>
            <body>
            <main>
            <h1>Iniciar sesión en el mock de identidad</h1>
            <p class="banner" role="note"><strong>Entorno de desarrollo.</strong> Todas las personas son ficticias y los datos se pierden al reiniciar. No uses datos reales.</p>
            """);

        if (error is not null)
        {
            builder.Append("<p class=\"error\" role=\"alert\">").Append(WebUtility.HtmlEncode(error)).Append("</p>");
        }

        builder.Append("<form method=\"post\" action=\"/mock/login\">");
        builder.Append("<input type=\"hidden\" name=\"").Append(WebUtility.HtmlEncode(tokens.FormFieldName))
            .Append("\" value=\"").Append(WebUtility.HtmlEncode(tokens.RequestToken)).Append("\">");
        builder.Append("<input type=\"hidden\" name=\"returnUrl\" value=\"").Append(WebUtility.HtmlEncode(returnUrl)).Append("\">");
        builder.Append("<fieldset><legend>Elige una persona</legend><ul>");

        var first = true;
        foreach (var persona in Personas.All)
        {
            var id = "persona-" + persona.Key.Replace('.', '-');
            var roles = persona.Roles.Count == 0 ? "sin rol" : string.Join(", ", persona.Roles);
            var status = persona.Status switch
            {
                PersonaStatus.Active => "activa",
                PersonaStatus.Inactive => "inactiva",
                _ => "bloqueada",
            };

            builder.Append("<li><label for=\"").Append(id).Append("\">")
                .Append("<input type=\"radio\" name=\"persona\" id=\"").Append(id).Append("\" value=\"").Append(WebUtility.HtmlEncode(persona.Key)).Append('"')
                .Append(first ? " required" : string.Empty).Append('>')
                .Append("<span><strong>").Append(WebUtility.HtmlEncode(persona.DisplayName)).Append("</strong> <code>")
                .Append(WebUtility.HtmlEncode(persona.Key)).Append("</code><br><span class=\"meta\">Roles: ")
                .Append(WebUtility.HtmlEncode(roles)).Append(" · Cuenta ").Append(status)
                .Append(" · Caso: ").Append(WebUtility.HtmlEncode(string.Join(", ", persona.Labels))).Append("</span></span></label></li>");
            first = false;
        }

        builder.Append("</ul></fieldset><button type=\"submit\">Continuar</button></form></main></body></html>");
        return builder.ToString();
    }
}
