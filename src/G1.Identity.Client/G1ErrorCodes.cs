namespace G1.Identity.Client;

/// <summary>
/// Códigos estables de error de la API de identidad (campo <c>code</c> de <c>application/problem+json</c>).
/// </summary>
public static class G1ErrorCodes
{
    /// <summary>401: no se ha enviado credencial.</summary>
    public const string SessionRequired = "identity.session.required";

    /// <summary>401: credencial caducada, revocada o inválida.</summary>
    public const string SessionInvalid = "identity.session.invalid";

    /// <summary>403: identidad válida sin permiso suficiente.</summary>
    public const string PermissionDenied = "identity.permission.denied";

    /// <summary>404: usuario o recurso inexistente o no visible.</summary>
    public const string UserNotFound = "identity.user.not_found";

    /// <summary>400: cuerpo, parámetros o cabeceras inválidos.</summary>
    public const string RequestInvalid = "identity.request.invalid";

    /// <summary>429: límite de peticiones superado.</summary>
    public const string RateLimited = "identity.rate_limited";

    /// <summary>500: error no expuesto al cliente.</summary>
    public const string InternalError = "identity.internal_error";
}
