namespace G1.Identity.Client;

/// <summary>
/// Códigos estables de los permisos v1 propiedad de G1.
/// </summary>
/// <remarks>
/// Los permisos de G2, G3 y G4 los publica cada módulo propietario. Un permiso desconocido se trata como no concedido.
/// </remarks>
public static class G1Permissions
{
    /// <summary>Consultar el resumen mínimo de otro usuario.</summary>
    public const string UsersSummaryRead = "identity.users.summary.read";

    /// <summary>Resolver hasta 100 identificadores de usuario por petición.</summary>
    public const string UsersLookup = "identity.users.lookup";

    /// <summary>Reservado para operaciones administrativas futuras; no habilita endpoints en v1.</summary>
    public const string Admin = "identity.admin";

    /// <summary>Todos los códigos de permiso de G1 en v1.</summary>
    public static IReadOnlyList<string> All { get; } = [UsersSummaryRead, UsersLookup, Admin];
}
