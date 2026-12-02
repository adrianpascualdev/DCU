using System.Diagnostics;
using G1.Identity.Client.Models;
using Microsoft.AspNetCore.Http;

namespace G1.Identity.Client;

/// <summary>
/// Construye y escribe errores <c>application/problem+json</c> con el formato del contrato de G1.
/// </summary>
public static class G1Problems
{
    /// <summary>Tipo de contenido de los errores.</summary>
    public const string ContentType = "application/problem+json";

    private const string TypeBaseUri = "https://identity.example.test/errors/";

    /// <summary>Crea un problema para la petición actual.</summary>
    /// <param name="httpContext">Contexto HTTP de la petición.</param>
    /// <param name="status">Código HTTP.</param>
    /// <param name="code">Código estable (ver <see cref="G1ErrorCodes"/>).</param>
    /// <param name="detail">Detalle legible en castellano; si es <see langword="null"/>, se usa el texto por defecto del código.</param>
    /// <param name="errors">Errores por campo, solo cuando es seguro exponerlos.</param>
    /// <returns>El problema.</returns>
    public static G1Problem Create(
        HttpContext httpContext,
        int status,
        string code,
        string? detail = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var (slug, title, defaultDetail) = Describe(code);
        return new G1Problem(
            TypeBaseUri + slug,
            title,
            status,
            detail ?? defaultDetail,
            httpContext.Request.Path.Value,
            code,
            Activity.Current?.Id ?? httpContext.TraceIdentifier,
            errors);
    }

    /// <summary>Escribe un problema en la respuesta.</summary>
    /// <param name="httpContext">Contexto HTTP de la petición.</param>
    /// <param name="status">Código HTTP.</param>
    /// <param name="code">Código estable (ver <see cref="G1ErrorCodes"/>).</param>
    /// <param name="detail">Detalle legible; si es <see langword="null"/>, se usa el texto por defecto del código.</param>
    /// <returns>Tarea completada al escribir la respuesta.</returns>
    public static Task WriteAsync(HttpContext httpContext, int status, string code, string? detail = null)
    {
        var problem = Create(httpContext, status, code, detail);
        httpContext.Response.StatusCode = status;
        httpContext.Response.Headers.CacheControl = "no-store";
        return httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: ContentType);
    }

    private static (string Slug, string Title, string Detail) Describe(string code) => code switch
    {
        G1ErrorCodes.SessionRequired => ("session-required", "Sesión requerida", "Debes iniciar sesión para acceder a este recurso."),
        G1ErrorCodes.SessionInvalid => ("session-invalid", "Sesión inválida", "La credencial ha caducado o no es válida."),
        G1ErrorCodes.PermissionDenied => ("permission-denied", "Permiso insuficiente", "No tienes permiso para consultar este recurso."),
        G1ErrorCodes.UserNotFound => ("user-not-found", "Recurso no encontrado", "El recurso solicitado no existe o no es visible."),
        G1ErrorCodes.RequestInvalid => ("request-invalid", "Petición inválida", "La petición no es válida."),
        G1ErrorCodes.RateLimited => ("rate-limited", "Demasiadas peticiones", "Inténtalo de nuevo más tarde."),
        G1ErrorCodes.InternalError => ("internal", "Error interno", "Se ha producido un error inesperado."),
        _ => ("unknown", "Error", "Se ha producido un error."),
    };
}
