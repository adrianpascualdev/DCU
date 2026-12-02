using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization.Infrastructure;

namespace G1.Identity.Client;

/// <summary>
/// Exige que el token de G1 conceda un permiso. Sirve para Minimal APIs y controladores.
/// </summary>
/// <param name="permission">Código de permiso (ver <see cref="G1Permissions"/> o los permisos de tu módulo).</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireG1PermissionAttribute(string permission) : AuthorizeAttribute, IAuthorizationRequirementData
{
    /// <summary>Código de permiso exigido.</summary>
    public string Permission { get; } = permission;

    /// <inheritdoc />
    public IEnumerable<IAuthorizationRequirement> GetRequirements() =>
    [
        new DenyAnonymousAuthorizationRequirement(),
        new ClaimsAuthorizationRequirement(G1ClaimTypes.Permissions, [Permission]),
    ];
}

/// <summary>
/// Exige que el token de G1 incluya al menos uno de los roles indicados.
/// </summary>
/// <param name="roles">Códigos de rol aceptados (ver <see cref="G1Roles"/>).</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireG1RoleAttribute(params string[] roles) : AuthorizeAttribute, IAuthorizationRequirementData
{
    /// <summary>Códigos de rol aceptados.</summary>
    public IReadOnlyList<string> AcceptedRoles { get; } = roles;

    /// <inheritdoc />
    public IEnumerable<IAuthorizationRequirement> GetRequirements() =>
    [
        new DenyAnonymousAuthorizationRequirement(),
        new ClaimsAuthorizationRequirement(G1ClaimTypes.Roles, AcceptedRoles),
    ];
}

/// <summary>
/// Extensiones de autorización por permiso y rol de G1 para Minimal APIs.
/// </summary>
public static class G1EndpointAuthorizationExtensions
{
    /// <summary>Exige que el token conceda el permiso indicado.</summary>
    /// <typeparam name="TBuilder">Tipo del builder del endpoint o grupo.</typeparam>
    /// <param name="builder">Endpoint o grupo de endpoints.</param>
    /// <param name="permission">Código de permiso.</param>
    /// <returns>El mismo builder.</returns>
    public static TBuilder RequireG1Permission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(new RequireG1PermissionAttribute(permission));

    /// <summary>Exige que el token incluya al menos uno de los roles indicados.</summary>
    /// <typeparam name="TBuilder">Tipo del builder del endpoint o grupo.</typeparam>
    /// <param name="builder">Endpoint o grupo de endpoints.</param>
    /// <param name="roles">Códigos de rol aceptados.</param>
    /// <returns>El mismo builder.</returns>
    public static TBuilder RequireG1Role<TBuilder>(this TBuilder builder, params string[] roles)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(new RequireG1RoleAttribute(roles));
}
