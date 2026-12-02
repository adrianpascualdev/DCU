# G1.Identity.Client

SDK de G1 para que las APIs de G2, G3 y G4 usen la identidad del club sin implementar login, usuarios ni autorización propia.

Incluye:

- **Validación de tokens de G1**: firma con JWKS, emisor, audiencia y caducidad, con `AddG1Authentication()`.
- **Autorización por permiso y rol**: `RequireG1Permission()`, `RequireG1Role()` y los atributos equivalentes para controladores.
- **Errores coherentes**: los 401 y 403 se devuelven como `application/problem+json` con los códigos del contrato.
- **Cliente tipado** `IG1IdentityClient` para `/api/v1/identity` (`/me`, resumen, lookup, sesiones y catálogos).
- **DTOs y constantes** del contrato v1: `G1Roles`, `G1Permissions`, `G1ClaimTypes`, `G1Scopes`, `G1Audiences` y `G1ErrorCodes`.

El contrato normativo es `specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml` en el repositorio de G1.

## Instalación

El paquete se genera en `artifacts/packages` al compilar el proyecto. Para consumirlo desde otro repositorio, añade esa carpeta, o el feed que publique G1, como origen en `nuget.config`:

```xml
<packageSources>
  <add key="g1-local" value="RUTA_AL_REPO_G1/artifacts/packages" />
</packageSources>
```

```bash
dotnet add package G1.Identity.Client --version 1.0.0
```

## Configuración

```json
{
  "G1Identity": {
    "Authority": "https://localhost:7180",
    "Audience": "g2-api"
  }
}
```

| Clave | Obligatoria | Descripción |
| --- | --- | --- |
| `Authority` | Sí | Emisor de G1. En desarrollo, el mock: `https://localhost:7180`. |
| `Audience` | Sí | Audiencia de tu API: `g2-api`, `g3-api` o `g4-api`. El mock las incluye todas en el token (provisional, D-016). |
| `RequireHttpsMetadata` | No | `true` por defecto. Ponlo a `false` solo si usas el mock por `http://localhost:5180`. |
| `ClockSkew` | No | Tolerancia de reloj; 2 minutos por defecto. |
| `WriteProblemDetails` | No | `true` por defecto: 401 y 403 en formato `problem+json`. |

## Uso en Minimal APIs

```csharp
using G1.Identity.Client;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddG1Authentication(builder.Configuration);
builder.Services.AddG1IdentityClient(builder.Configuration).ForwardCurrentUserAccessToken();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

// Cualquier usuario autenticado con G1.
app.MapGet("/api/v1/my-teams", (ClaimsPrincipal user) => Results.Ok(new { userId = user.GetG1UserId() }))
   .RequireAuthorization();

// Solo entrenadores o gestores deportivos.
app.MapGet("/api/v1/squads", () => Results.Ok())
   .RequireG1Role(G1Roles.Coach, G1Roles.SportsManager);

// Resolver nombres de usuarios a partir de sus userId, en nombre del usuario actual.
app.MapPost("/api/v1/attendance/names", async (string[] userIds, IG1IdentityClient g1, CancellationToken ct) =>
{
    var result = await g1.LookupUsersAsync(userIds, ct);
    return Results.Ok(result.Users);
}).RequireG1Permission(G1Permissions.UsersLookup);

app.Run();
```

## Uso en controladores

```csharp
[ApiController]
[Route("api/v1/fees")]
[RequireG1Role(G1Roles.ClubAdmin)]
public sealed class FeesController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { userId = User.GetG1UserId() });
}
```

## Claims del access token

| Claim | Contenido | Lectura |
| --- | --- | --- |
| `sub` | `userId` opaco | `User.GetG1UserId()` |
| `sid` | `sessionId` | `User.GetG1SessionId()` |
| `roles` | Códigos de rol | `User.GetG1Roles()`, `User.HasG1Role(...)` |
| `permissions` | Códigos de permiso | `User.GetG1Permissions()`, `User.HasG1Permission(...)` |
| `aud` | `identity-api`, `g2-api`, `g3-api` y `g4-api` (provisional) | Validado por `AddG1Authentication()` |

Los roles y permisos son una fotografía del momento de emisión. Si se retira un rol o se cierra la sesión, el token sigue siendo válido en tu API hasta su `exp`, como máximo 5 minutos.

## Reglas para los consumidores

- Guarda solo el `userId`. No guardes correo ni nombre como clave.
- Trata los permisos desconocidos como no concedidos.
- Resuelve los ámbitos (equipo, categoría, colectivo) con el `userId` y tus propios datos. G1 no los interpreta.
- No pidas a G1 correos ni teléfonos de terceros. Los contactos de socios los da G3.

## Errores del cliente

`IG1IdentityClient` lanza `G1IdentityApiException` con `StatusCode` y `ErrorCode` (`identity.permission.denied`, `identity.request.invalid`, etc.). `GetUserSummaryAsync` devuelve `null` y `RevokeSessionAsync` devuelve `false` cuando G1 responde 404.

## Skills para GitHub Copilot

Al restaurar el paquete se copia la skill `g1-identity-client` en `.github/skills/` de tu solución. Para desactivarlo, añade `<G1IdentityClientDisableSkillsCopy>true</G1IdentityClientDisableSkillsCopy>` en tu `.csproj`.
