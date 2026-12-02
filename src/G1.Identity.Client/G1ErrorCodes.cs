namespace G1.Identity.Client;

/// <summary>
/// Códigos estables de error (campo <c>code</c> de <c>application/problem+json</c>, acuerdo G1 v1.1).
/// </summary>
public static class G1ErrorCodes
{
    /// <summary>400: petición mal formada.</summary>
    public const string InvalidRequest = "INVALID_REQUEST";

    /// <summary>401: token ausente, caducado, revocado, con firma o audiencia incorrectas.</summary>
    public const string Unauthenticated = "UNAUTHENTICATED";

    /// <summary>403: token válido sin el permiso o scope necesario.</summary>
    public const string Forbidden = "FORBIDDEN";

    /// <summary>404: la identidad no existe.</summary>
    public const string UserNotFound = "USER_NOT_FOUND";

    /// <summary>404: el actor no tiene delegación activa sobre el menor.</summary>
    public const string DelegationNotFound = "DELEGATION_NOT_FOUND";

    /// <summary>404: recurso inexistente.</summary>
    public const string NotFound = "NOT_FOUND";

    /// <summary>429: límite de peticiones superado.</summary>
    public const string RateLimited = "RATE_LIMITED";

    /// <summary>500: error no expuesto al cliente.</summary>
    public const string InternalError = "INTERNAL_ERROR";
}
