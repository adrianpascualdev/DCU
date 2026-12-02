using System.Text.RegularExpressions;
using G1.Identity.Client;
using G1.Identity.Client.Models;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Security;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace G1.Identity.Mock.Endpoints;

/// <summary>
/// API de identidad v1: <c>/api/v1/identity</c>.
/// </summary>
internal static partial class IdentityEndpoints
{
    public const string CsrfHeader = "X-G1-CSRF";
    private const int MaxLookupBatch = 100;

    public static void MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/identity")
            .RequireAuthorization()
            .AddEndpointFilter(RequireCsrfHeaderForCookieWrites);

        var identity = api.MapGroup(string.Empty).WithTags("Identity").AddEndpointFilter(NoStore);
        identity.MapGet("/me", GetCurrentIdentity);
        identity.MapGet("/users/{userId}/summary", GetUserSummary).RequireG1Permission(G1Permissions.UsersSummaryRead);
        identity.MapPost("/users/lookup", LookupUsers).RequireG1Permission(G1Permissions.UsersLookup);

        var sessions = api.MapGroup(string.Empty).WithTags("Sessions").AddEndpointFilter(NoStore);
        sessions.MapGet("/sessions", ListSessions);
        sessions.MapDelete("/sessions/{sessionId}", RevokeSession);
        sessions.MapPost("/sessions/revoke-all", RevokeAllSessions);
        sessions.MapPost("/logout", LogoutAsync);

        var catalog = api.MapGroup("/catalog").WithTags("Catalog");
        catalog.MapGet("/roles", (HttpContext context) => WithETag(context, Catalog.Roles, "roles"));
        catalog.MapGet("/permissions", (HttpContext context) => WithETag(context, Catalog.Permissions, "permissions"));
    }

    private static IResult GetCurrentIdentity(HttpContext context, MockStore store)
    {
        var persona = Personas.FindByUserId(context.User.GetG1UserId());
        var session = store.FindSession(context.User.GetG1SessionId() ?? string.Empty);
        if (persona is null || session is null)
        {
            return Problem(context, StatusCodes.Status401Unauthorized, G1ErrorCodes.SessionInvalid);
        }

        return Results.Ok(new MeResponse(
            persona.UserId,
            persona.DisplayName,
            persona.Email,
            persona.EmailVerified,
            persona.PhoneVerified,
            persona.Roles,
            persona.Permissions,
            session.SessionId,
            session.CreatedAt,
            session.ExpiresAt,
            MockPersona.AuthenticationMethods));
    }

    private static IResult GetUserSummary(HttpContext context, string userId)
    {
        var persona = UserIdRegex().IsMatch(userId) ? Personas.FindByUserId(userId) : null;
        return persona is null
            ? Problem(context, StatusCodes.Status404NotFound, G1ErrorCodes.UserNotFound)
            : Results.Ok(persona.ToSummary());
    }

    private static IResult LookupUsers(HttpContext context, [FromBody] LookupRequest? request)
    {
        if (request?.UserIds is not { Count: > 0 } userIds)
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.RequestInvalid,
                "Indica entre 1 y 100 identificadores en userIds.",
                new Dictionary<string, string[]> { ["userIds"] = ["Debe contener al menos un identificador."] });
        }

        if (userIds.Count > MaxLookupBatch)
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.RequestInvalid,
                "El lote supera el máximo de 100 identificadores.",
                new Dictionary<string, string[]> { ["userIds"] = ["Máximo 100 identificadores por petición."] });
        }

        var invalid = userIds.Where(id => id is null || !UserIdRegex().IsMatch(id)).ToList();
        if (invalid.Count > 0)
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.RequestInvalid,
                "Hay identificadores con formato inválido.",
                new Dictionary<string, string[]> { ["userIds"] = ["Cada identificador debe tener el formato usr_…"] });
        }

        var users = new List<UserSummary>();
        var missing = new List<string>();
        foreach (var userId in userIds.Distinct(StringComparer.Ordinal))
        {
            if (Personas.FindByUserId(userId) is { } persona)
            {
                users.Add(persona.ToSummary());
            }
            else
            {
                missing.Add(userId);
            }
        }

        return Results.Ok(new LookupResponse(users, missing));
    }

    private static IResult ListSessions(HttpContext context, MockStore store, int? page, int? pageSize)
    {
        var pageNumber = page ?? 1;
        var size = pageSize ?? 20;
        if (pageNumber < 1 || size is < 1 or > 100)
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.RequestInvalid,
                "page debe ser mayor que 0 y pageSize estar entre 1 y 100.");
        }

        var currentSessionId = context.User.GetG1SessionId();
        var all = store.ListActiveSessions(context.User.GetG1UserId()!);
        var items = all
            .Skip((pageNumber - 1) * size)
            .Take(size)
            .Select(session => new SessionInfo(
                session.SessionId,
                session.SessionId == currentSessionId,
                session.CreatedAt,
                session.LastSeenAt,
                session.ExpiresAt,
                session.ClientId,
                session.DeviceLabel))
            .ToList();

        return Results.Ok(new SessionList(items, pageNumber, size, all.Count));
    }

    private static IResult RevokeSession(HttpContext context, MockStore store, string sessionId)
    {
        var session = store.FindSession(sessionId);

        // Una sesión ajena responde igual que una inexistente para no permitir enumeración.
        if (session is null || session.UserId != context.User.GetG1UserId())
        {
            return Problem(context, StatusCodes.Status404NotFound, G1ErrorCodes.UserNotFound, "La sesión no existe o no es visible.");
        }

        store.RevokeSession(sessionId, "user_revoked");
        return Results.NoContent();
    }

    private static IResult RevokeAllSessions(HttpContext context, MockStore store, [FromBody] RevokeAllRequest? request)
    {
        var keepCurrent = request?.KeepCurrentSession ?? true;
        store.RevokeAllSessions(context.User.GetG1UserId()!, keepCurrent ? context.User.GetG1SessionId() : null, "user_revoked");
        return Results.NoContent();
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, MockStore store)
    {
        store.RevokeSession(context.User.GetG1SessionId()!, "logout");
        if (MockAuthentication.IsCookieAuthenticated(context))
        {
            await context.SignOutAsync(MockAuthentication.CookieScheme);
        }

        return Results.NoContent();
    }

    private static IResult WithETag<T>(HttpContext context, T body, string name)
    {
        var etag = $"\"{name}-{Catalog.Version}\"";
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = "private, no-cache";

        return context.Request.Headers.IfNoneMatch.Contains(etag)
            ? Results.StatusCode(StatusCodes.Status304NotModified)
            : Results.Ok(body);
    }

    private static async ValueTask<object?> NoStore(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(context);
    }

    /// <summary>
    /// Con cookie, las escrituras exigen la cabecera <c>X-G1-CSRF</c>: un origen ajeno no puede enviarla sin superar CORS.
    /// </summary>
    private static async ValueTask<object?> RequireCsrfHeaderForCookieWrites(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsGet(http.Request.Method)
            && !HttpMethods.IsHead(http.Request.Method)
            && MockAuthentication.IsCookieAuthenticated(http)
            && !http.Request.Headers.ContainsKey(CsrfHeader))
        {
            return Problem(http, StatusCodes.Status400BadRequest, G1ErrorCodes.RequestInvalid,
                $"Con sesión por cookie, las escrituras requieren la cabecera {CsrfHeader}.");
        }

        return await next(context);
    }

    private static IResult Problem(HttpContext context, int status, string code, string? detail = null, IReadOnlyDictionary<string, string[]>? errors = null) =>
        Results.Json(G1Problems.Create(context, status, code, detail, errors), statusCode: status, contentType: G1Problems.ContentType);

    [GeneratedRegex("^usr_[A-Za-z0-9_-]+$")]
    private static partial Regex UserIdRegex();
}
