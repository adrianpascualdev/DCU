---
name: g1-identity-client
description: 'Integra la autenticación y autorización de G1 (identidad del club) en una API ASP.NET Core de G2, G3 o G4 con el paquete G1.Identity.Client. Úsala cuando haya que proteger endpoints con el token de G1, exigir un rol o permiso, leer el userId, sessionId, roles o permisos del usuario, llamar a /api/v1/identity (me, resumen de usuarios, lookup por lote, sesiones, catálogos) o probar contra el mock de identidad.'
---

# Integrar G1.Identity.Client

Guía para que una API de un módulo (G2, G3 o G4) valide los tokens de G1 y consulte su API de identidad.

## Cuándo usar esta skill

- Proteger endpoints con el access token de G1.
- Exigir un permiso o un rol de G1.
- Obtener el `userId` del usuario para relacionarlo con datos propios del módulo.
- Resolver nombres de usuarios a partir de sus `userId`.

## Reglas que no se negocian

- El único identificador que se guarda es el `userId` (`usr_…`). Es opaco: no se interpreta ni se genera.
- Los permisos desconocidos se tratan como no concedidos.
- G1 no resuelve ámbitos (equipo, categoría, colectivo): el módulo los resuelve con el `userId` y sus datos.
- G1 no expone correo ni teléfono de terceros. Los contactos de socios los da G3.
- No se implementa login, registro ni contraseñas propias en ningún módulo.

## Pasos

1. Añadir la configuración en `appsettings.Development.json`:

   ```json
   "G1Identity": {
     "Authority": "https://localhost:7180",
     "Audience": "g2-api"
   }
   ```

2. Registrar autenticación y cliente en `Program.cs`:

   ```csharp
   builder.Services.AddG1Authentication(builder.Configuration);
   builder.Services.AddG1IdentityClient(builder.Configuration).ForwardCurrentUserAccessToken();
   ```

3. Activar el pipeline: `app.UseAuthentication(); app.UseAuthorization();`.

4. Proteger endpoints:

   ```csharp
   app.MapGet("/api/v1/teams", handler).RequireAuthorization();
   app.MapGet("/api/v1/admin", handler).RequireG1Role(G1Roles.ClubAdmin);
   app.MapPost("/api/v1/lookup", handler).RequireG1Permission(G1Permissions.UsersLookup);
   ```

5. Leer la identidad: `user.GetG1UserId()`, `user.GetG1Roles()`, `user.HasG1Permission(code)`.

6. Consultar G1 con `IG1IdentityClient` inyectado (`GetCurrentIdentityAsync`, `LookupUsersAsync`, `GetUserSummaryAsync`).

## Errores

Los 401 y 403 salen como `application/problem+json` con `code` `identity.session.required`, `identity.session.invalid` o `identity.permission.denied`. Las llamadas a G1 fallidas lanzan `G1IdentityApiException` con `StatusCode` y `ErrorCode`.
