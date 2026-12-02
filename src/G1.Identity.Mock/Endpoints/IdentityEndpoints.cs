using System.Text.RegularExpressions;
using G1.Identity.Client;
using G1.Identity.Client.Models;
using G1.Identity.Mock.Fixtures;
using G1.Identity.Mock.Security;
using G1.Identity.Mock.State;
using Microsoft.AspNetCore.Mvc;

namespace G1.Identity.Mock.Endpoints;

/// <summary>
/// API de identidad: <c>/api/v1/identity</c>. Solo Bearer con audiencia <c>identity-api</c> y scope <c>identity.api</c>.
/// </summary>
internal static partial class IdentityEndpoints
{
    private const int MaxBatch = 100;

    public static void MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/identity").RequireAuthorization().AddEndpointFilter(NoStore);

        // Contratos intergrupales (acuerdo G1 v1.1).
        var integration = api.MapGroup(string.Empty).WithTags("Integration");
        integration.MapGet("/users/{userId}/verification", VerifyUser).RequireG1Permission(G1Permissions.UsersVerify);
        integration.MapGet("/me/delegations/{subjectUserId}", GetDelegation).RequireAuthorization(MockAuthentication.UserPolicy);
        integration.MapPost("/contacts/lookup", LookupContacts).RequireG1Permission(G1Permissions.ContactsRead);

        var identity = api.MapGroup(string.Empty).WithTags("Identity");
        identity.MapGet("/me", GetCurrentIdentity).RequireAuthorization(MockAuthentication.UserPolicy);
        identity.MapGet("/users/{userId}/summary", GetUserSummary).RequireG1Permission(G1Permissions.UsersSummaryRead);
        identity.MapPost("/users/lookup", LookupUsers).RequireG1Permission(G1Permissions.UsersLookup);

        var sessions = api.MapGroup(string.Empty).WithTags("Sessions").RequireAuthorization(MockAuthentication.UserPolicy);
        sessions.MapGet("/sessions", ListSessions);
        sessions.MapDelete("/sessions/{sessionId}", RevokeSession);
        sessions.MapPost("/sessions/revoke-all", RevokeAllSessions);
        sessions.MapPost("/logout", Logout);

        var catalog = api.MapGroup("/catalog").WithTags("Catalog");
        catalog.MapGet("/roles", (HttpContext context) => WithETag(context, Catalog.Roles, "roles"));
        catalog.MapGet("/permissions", (HttpContext context) => WithETag(context, Catalog.Permissions, "permissions"));
    }

    private static IResult VerifyUser(HttpContext context, ILoggerFactory loggers, string userId)
    {
        if (!UserIdRegex().IsMatch(userId))
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.InvalidRequest, "El userId debe tener el formato usr_…");
        }

        var persona = Personas.FindByUserId(userId);
        Audit(loggers, context, "verificación de identidad", userId, persona is null ? "no encontrada" : persona.VerificationStatus);

        return persona is null
            ? Problem(context, StatusCodes.Status404NotFound, G1ErrorCodes.UserNotFound)
            : Results.Ok(new IdentityVerification(persona.UserId, persona.VerificationStatus));
    }

    private static IResult GetDelegation(HttpContext context, ILoggerFactory loggers, string subjectUserId)
    {
        // El actor es siempre el sub del token: no se acepta un guardianUserId del cliente.
        var actor = Personas.FindByUserId(context.User.GetG1UserId());
        var delegation = actor?.Delegations.FirstOrDefault(item => item.SubjectUserId == subjectUserId);
        Audit(loggers, context, "consulta de delegación", subjectUserId, delegation is null ? "sin delegación" : string.Join(",", delegation.Modules));

        return delegation is null
            ? Problem(context, StatusCodes.Status404NotFound, G1ErrorCodes.DelegationNotFound)
            : Results.Ok(delegation);
    }

    private static IResult LookupContacts(HttpContext context, ILoggerFactory loggers, [FromBody] ContactsLookupRequest? request)
    {
        if (request?.Purpose != ContactPurposes.ClubNotification)
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.InvalidRequest,
                $"purpose debe ser {ContactPurposes.ClubNotification}.",
                new Dictionary<string, string[]> { ["purpose"] = [$"Valor admitido: {ContactPurposes.ClubNotification}."] });
        }

        if (ValidateUserIds(context, request.UserIds) is { } invalid)
        {
            return invalid;
        }

        var items = request.UserIds
            .Distinct(StringComparer.Ordinal)
            .Select(Personas.FindByUserId)
            .OfType<MockPersona>()
            .Select(persona => new ContactEntry(persona.UserId, persona.AuthorizedChannels))
            .Where(entry => entry.Channels.Count > 0)
            .ToList();

        Audit(loggers, context, "consulta de contactos", $"{request.UserIds.Count} usuarios", $"{items.Count} con canal autorizado");
        return Results.Ok(new ContactsLookupResponse(items));
    }

    private static IResult GetCurrentIdentity(HttpContext context, MockStore store)
    {
        var persona = Personas.FindByUserId(context.User.GetG1UserId());
        var session = store.FindSession(context.User.GetG1SessionId() ?? string.Empty);
        if (persona is null || session is null)
        {
            return Problem(context, StatusCodes.Status401Unauthorized, G1ErrorCodes.Unauthenticated);
        }

        return Results.Ok(new MeResponse(
            persona.UserId,
            persona.DisplayName,
            persona.Email,
            persona.EmailVerified,
            persona.PhoneVerified,
            persona.Roles,
            context.User.GetG1Permissions(),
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
        if (ValidateUserIds(context, request?.UserIds) is { } invalid)
        {
            return invalid;
        }

        var users = new List<UserSummary>();
        var missing = new List<string>();
        foreach (var userId in request!.UserIds.Distinct(StringComparer.Ordinal))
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
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.InvalidRequest,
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
            return Problem(context, StatusCodes.Status404NotFound, G1ErrorCodes.NotFound, "La sesión no existe.");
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

    private static IResult Logout(HttpContext context, MockStore store)
    {
        store.RevokeSession(context.User.GetG1SessionId()!, "logout");
        return Results.NoContent();
    }

    private static IResult? ValidateUserIds(HttpContext context, IReadOnlyList<string>? userIds)
    {
        if (userIds is not { Count: > 0 and <= MaxBatch })
        {
            return Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.InvalidRequest,
                "Indica entre 1 y 100 identificadores en userIds.",
                new Dictionary<string, string[]> { ["userIds"] = ["Entre 1 y 100 identificadores por petición."] });
        }

        return userIds.Any(id => id is null || !UserIdRegex().IsMatch(id))
            ? Problem(context, StatusCodes.Status400BadRequest, G1ErrorCodes.InvalidRequest,
                "Hay identificadores con formato inválido.",
                new Dictionary<string, string[]> { ["userIds"] = ["Cada identificador debe tener el formato usr_…"] })
            : null;
    }

    private static void Audit(ILoggerFactory loggers, HttpContext context, string operation, string target, string outcome) =>
        loggers.CreateLogger("G1.Identity.Mock.Audit").LogInformation(
            "Auditoría: {Operation} por {Actor} (cliente {ClientId}) sobre {Target}: {Outcome}.",
            operation,
            context.User.GetG1UserId(),
            context.User.FindFirst(G1ClaimTypes.ClientId)?.Value,
            target,
            outcome);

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

    private static IResult Problem(HttpContext context, int status, string code, string? detail = null, IReadOnlyDictionary<string, string[]>? errors = null) =>
        Results.Json(G1Problems.Create(context, status, code, detail, errors), statusCode: status, contentType: G1Problems.ContentType);

    [GeneratedRegex("^usr_[A-Za-z0-9_-]+$")]
    private static partial Regex UserIdRegex();
}
