---
name: g1-identity-client
description: 'Integra la identidad de G1 en un backend ASP.NET Core de G2, G3 o G4 con el paquete G1.Identity.Client (acuerdo G1 v1.1). Úsala para validar los tokens de G1 por audiencia y scope, exigir permisos o roles, leer el userId, obtener tokens de servicio con Client Credentials (g3-service, g4-service), verificar identidades antes de crear membresías, consultar contactos consentidos o delegaciones de tutor, o probar contra el mock de identidad.'
---

# Integrar G1.Identity.Client

Guía para que el backend de un módulo valide los tokens de G1 y llame a G1 u otros módulos con tokens de servicio.

## Reglas que no se negocian

- Cada access token tiene una sola audiencia. Tu API valida solo la suya: `deportiva-api` (G2), `socios-api` (G3) o `g4-api` (G4).
- El único identificador de persona que se guarda es el `userId` (`sub`). Es opaco y estable.
- Los permisos son concesiones explícitas; no se deducen de los roles. Un rol (por ejemplo, `tutor`) no concede acceso por sí solo.
- Deniega por defecto. Los permisos o roles enviados por el navegador no son autoridad; el ID token no es un token de API.
- Los secretos de `g3-service` y `g4-service` van en el gestor de secretos o en `dotnet user-secrets`, nunca en el repositorio ni en el frontend.
- El emisor se lee de `Identity:Authority` u `OIDC_AUTHORITY`; no se fija en el código.
- G4 no guarda copias de contactos; G3 no crea membresías si G1 no confirma una identidad activa.

## Pasos

1. Configuración (`appsettings.Development.json`):

   ```json
   "Identity": {
     "Authority": "https://localhost:7180",
     "Audience": "socios-api"
   }
   ```

2. Autenticación en `Program.cs`, con `app.UseAuthentication(); app.UseAuthorization();`:

   ```csharp
   builder.Services.AddG1Authentication(builder.Configuration);
   ```

3. Proteger endpoints:

   ```csharp
   app.MapGet("/api/v1/socios/me", handler).RequireAuthorization();
   app.MapGet("/api/v1/socios/integration/events", handler).RequireG1Permission(G1ModulePermissions.SociosEventsRead);
   ```

4. Llamadas de servicio (solo G3 y G4). Secreto con `dotnet user-secrets set "Identity:ServiceClient:ClientSecret" "..."`:

   ```csharp
   builder.Services.AddG1IdentityClient(builder.Configuration).UseG1ServiceCredentials();
   builder.Services.AddHttpClient("socios", c => c.BaseAddress = new(url)).UseG1ServiceCredentials(G1Scopes.SociosApi);
   ```

5. Contratos de G1: `VerifyUserAsync` (G3, `null` si no existe), `LookupContactsAsync` (G4) y `GetDelegationAsync` (G2 y G3, con el token del tutor de audiencia `identity-api`).

## Probar contra el mock

- Personas: `GET https://localhost:7180/api/v1/identity/mock/personas`.
- Casos de token inválido: `token.expired`, `token.revoked`, `token.wrong-audience`, `token.invalid-signature` deben dar 401.
- Secretos de prueba del mock: `mock-solo-desarrollo-g3-service`, `mock-solo-desarrollo-g4-service`.

## Errores

Tu API devuelve 401 `UNAUTHENTICATED` y 403 `FORBIDDEN` en `application/problem+json`. Las llamadas a G1 fallidas lanzan `G1IdentityApiException` con `StatusCode` y `ErrorCode` (`USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `FORBIDDEN`, …).
