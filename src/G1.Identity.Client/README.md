# G1.Identity.Client

SDK de G1 para que los backends de G2, G3 y G4 usen la identidad del club según el acuerdo de integración G1 v1.1, sin implementar login, usuarios ni autorización propia.

Incluye:

- **Validación de tokens de G1** con `AddG1Authentication()`: firma RS256 con JWKS, `iss`, `aud` exacta, `exp`, `nbf` y el scope de tu API.
- **Autorización por permiso y rol**: `RequireG1Permission()`, `RequireG1Role()` y los atributos para controladores. Deniegan por defecto.
- **Tokens de servicio** (Client Credentials) para `g3-service` y `g4-service`, uno por audiencia, en caché y renovados antes de caducar: `UseG1ServiceCredentials(scope)`.
- **Cliente tipado** `IG1IdentityClient`: `VerifyUserAsync` (G3), `LookupContactsAsync` (G4) y `GetDelegationAsync` (G2 y G3).
- **Errores coherentes**: 401 y 403 en `application/problem+json` con los códigos del acuerdo.
- **DTOs y constantes**: `G1Roles`, `G1Permissions`, `G1ModulePermissions`, `G1Scopes`, `G1Audiences`, `G1Clients`, `G1ClaimTypes` y `G1ErrorCodes`.

El contrato normativo es `openapi.v1.yaml` (versión 2.0.0) del repositorio de G1.

## Instalación

Añade la carpeta con el `.nupkg`, o el feed que publique G1, como origen en `nuget.config`:

```xml
<packageSources>
  <add key="g1-local" value="RUTA/A/paquetes" />
</packageSources>
```

```bash
dotnet add package G1.Identity.Client --version 2.0.0
```

## Configuración

El emisor se configura por entorno: `Identity:Authority` o, si falta, `OIDC_AUTHORITY`. No lo fijes en el código.

```json
{
  "Identity": {
    "Authority": "https://localhost:7180",
    "Audience": "socios-api"
  }
}
```

| Clave | Obligatoria | Descripción |
| --- | --- | --- |
| `Authority` | Sí (u `OIDC_AUTHORITY`) | Emisor de G1. En desarrollo, el mock: `https://localhost:7180`. |
| `Audience` | Sí | Audiencia exacta de tu API: `deportiva-api`, `socios-api` o `g4-api`. |
| `RequiredScope` | No | Por defecto, el de la audiencia (`deportiva.api`, `socios.api`, `g4.api`). |
| `ServiceClient:ClientId` | Solo para llamadas de servicio | `g3-service` o `g4-service`. |
| `ServiceClient:ClientSecret` | Solo para llamadas de servicio | Desde el gestor de secretos o `dotnet user-secrets`; nunca en el repositorio. |
| `ClockSkew` | No | Tolerancia de reloj; 2 minutos. |
| `WriteProblemDetails` | No | `true`: 401 y 403 en `problem+json`. |

## Proteger tu API

```csharp
using G1.Identity.Client;

builder.Services.AddG1Authentication(builder.Configuration);

app.UseAuthentication();
app.UseAuthorization();

// Cualquier persona autenticada con un token de tu audiencia.
app.MapGet("/api/v1/socios/me", (ClaimsPrincipal user) => Results.Ok(new { userId = user.GetG1UserId() }))
   .RequireAuthorization();

// Endpoint para otro módulo: exige un permiso de servicio concreto.
app.MapGet("/api/v1/socios/integration/events", handler)
   .RequireG1Permission(G1ModulePermissions.SociosEventsRead);
```

En controladores: `[RequireG1Permission(G1ModulePermissions.SociosEventsRead)]` o `[RequireG1Role(G1Roles.Coach)]`.

Un rol no concede acceso por sí solo: combina el rol o permiso con tus propias reglas de ámbito.

## Llamar a G1 o a otro módulo con un token de servicio

```csharp
// Cliente de G1 con token de servicio (scope identity.api).
builder.Services.AddG1IdentityClient(builder.Configuration).UseG1ServiceCredentials();

// G4: clientes hacia G2 y G3 con tokens de su audiencia.
builder.Services.AddHttpClient("socios", c => c.BaseAddress = new(sociosUrl)).UseG1ServiceCredentials(G1Scopes.SociosApi);
builder.Services.AddHttpClient("deportiva", c => c.BaseAddress = new(deportivaUrl)).UseG1ServiceCredentials(G1Scopes.DeportivaApi);
```

```csharp
// G3: verificar antes de crear una membresía.
var verification = await g1.VerifyUserAsync(userId, ct);
if (verification is null) { /* 422 IDENTITY_NOT_FOUND */ }
else if (!verification.IsActive) { /* 403 IDENTITY_INACTIVE */ }
// Si G1 responde 401/403 o no responde, se lanza una excepción: no crees la membresía y permite reintentar.

// G4: canales verificados y consentidos para club-notification. No guardes copias.
var contacts = await g1.LookupContactsAsync(recipientUserIds, ct);
```

Para `GetDelegationAsync` se necesita el token del tutor con audiencia `identity-api`: usa `ForwardCurrentUserAccessToken()` en lugar de `UseG1ServiceCredentials()` cuando la petición entrante traiga ese token.

## Claims

| Claim | Token de usuario | Token de servicio | Lectura |
| --- | --- | --- | --- |
| `sub` | `userId` opaco | `client_id` del servicio | `User.GetG1UserId()` |
| `aud` | Una audiencia | Una audiencia | Validada por `AddG1Authentication()` |
| `scope` | Scopes concedidos | Un scope | Validado por `AddG1Authentication()` |
| `roles` | Roles comunes y de módulo | — | `User.GetG1Roles()`, `User.HasG1Role(...)` |
| `permissions` | Los de tu audiencia | Los de tu audiencia | `User.GetG1Permissions()`, `User.HasG1Permission(...)` |
| `sid` | Sesión | — | `User.GetG1SessionId()` |

Los roles y permisos son una fotografía del momento de emisión: un token sigue siendo válido hasta su `exp`, como máximo 5 minutos.

## Errores

- Tu API responde 401 `UNAUTHENTICATED` (sin token, caducado, firma o audiencia incorrectas, sin el scope) y 403 `FORBIDDEN` (sin permiso).
- `IG1IdentityClient` lanza `G1IdentityApiException` con `StatusCode` y `ErrorCode`. `VerifyUserAsync` y `GetDelegationAsync` devuelven `null` ante 404.

## Skills para GitHub Copilot

Al restaurar el paquete se copia la skill `g1-identity-client` en `.github/skills/` de tu solución. Para desactivarlo, añade `<G1IdentityClientDisableSkillsCopy>true</G1IdentityClientDisableSkillsCopy>` en tu `.csproj`.
