using System.Net;
using G1.Identity.Client.Models;

namespace G1.Identity.Client;

/// <summary>
/// Error devuelto por la API de identidad de G1.
/// </summary>
public sealed class G1IdentityApiException : Exception
{
    /// <summary>Crea la excepción a partir del código HTTP y del problema devuelto.</summary>
    /// <param name="statusCode">Código HTTP de la respuesta.</param>
    /// <param name="problem">Cuerpo <c>application/problem+json</c>, si la respuesta lo incluía.</param>
    public G1IdentityApiException(HttpStatusCode statusCode, G1Problem? problem)
        : base(problem?.Detail ?? problem?.Title ?? $"La API de identidad de G1 respondió {(int)statusCode}.")
    {
        StatusCode = statusCode;
        Problem = problem;
    }

    /// <summary>Código HTTP de la respuesta.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Problema devuelto por la API, si existe.</summary>
    public G1Problem? Problem { get; }

    /// <summary>Código estable del error (ver <see cref="G1ErrorCodes"/>), si existe.</summary>
    public string? ErrorCode => Problem?.Code;
}
