# Corrección del logout OIDC — limpieza de `__Host-g1.api-session`

- **Fecha**: 2026-12-16
- **Rama local**: `dev1/fix-logout-cookie-dedicada` (independiente, sin publicar)
- **Base**: `dev1/integracion-g1-2.0.0-definitiva@98c73a9`
- **Ámbito**: logout OIDC, limpieza de cookie dedicada, concurrencia e invalidez de cookie.
- **Contratos/configuración**: sin cambios. `tasks.md`: sin cambios.

## 1. Comportamiento anterior

`OidcEndpoints.CompleteLogoutAsync` capturaba el `sid` de la cookie dedicada
antes de revocar y después ejecutaba:

```csharp
if (closeBrowser || string.Equals(dedicatedSessionId, pending.SessionId, ...))
{
    await SessionCookieAuthentication.SignOutAsync(context);
}
```

Si el navegador tenía la cookie SSO de A y la cookie dedicada activa de B, al
cerrar la última sesión de A (`closeBrowser = true`) también se borraba la
cookie dedicada de B, aunque la sesión B siguiera activa. `SessionEndpoints` ya
usaba `SignOutIfInactiveAsync`, pero `OidcEndpoints` conservaba la condición
antigua.

Además, `SignOutIfInactiveAsync` retornaba sin borrar la cookie cuando
`AuthenticateAsync` fallaba antes de `OnValidatePrincipal` (por ejemplo, cookie
manipulada o no descifrable), dejándola en el navegador aunque el servidor la
rechazara.

## 2. Comportamiento nuevo

- `OidcEndpoints.CompleteLogoutAsync` elimina la captura de `dedicatedSessionId`
  y la condición `closeBrowser || sid == pending.SessionId`.
- Tras revocar la sesión pendiente, llama a
  `SessionCookieAuthentication.SignOutIfInactiveAsync(context)`.
- `SignOutIfInactiveAsync`:
  - no hace nada si no hay cookie dedicada;
  - autentica el esquema `G1.Session`;
  - si la autenticación falla (cookie no descifrable, caducada o sesión ya
    rechazada), borra la cookie de forma idempotente sin autenticar la petición;
  - si autentica, vuelve a consultar `ISessionService.ListActive` (la
    autenticación puede estar cacheada en la misma petición) y solo borra la
    cookie cuando su `sid` ya no está activo.
- `sid` sigue siendo el identificador de sesión y `browser_id` solo el claim
  firmado de comprobación.
- No se alteran antiforgery, confirmación de logout, revocación de sesión SSO,
  OpenIddict ni `closeBrowser` para la cookie SSO.

## 3. Carreras y sesiones revocadas

- Revocar una sesión es una operación bloqueada y monotónica en
  `SessionService`: una sesión revocada no vuelve a activo ni puede recrearse con
  el mismo `sid`.
- Si una sesión se revoca después de `ListActive` y antes de `SignOutAsync`, la
  cookie puede quedar momentáneamente en el navegador, pero la siguiente
  petición la rechaza en `OnValidatePrincipal` y la elimina. No hay reutilización
  de la sesión revocada.
- Si la cookie no se puede descifrar o validar, se elimina; el fallo no concede
  autenticación ni permite reutilizar sesiones revocadas.
- Las sesiones concurrentes activas del mismo navegador u otro usuario no se
  borran al revocar una sesión ajena.

## 4. Pruebas añadidas

En `tests/G1.Identity.ContractTests/DedicatedSessionCookieTests.cs`:

1. `LogoutOfPersonaADoesNotClearActiveDedicatedCookieOfPersonaB`: cambio de
   persona en el mismo navegador; logout de A no borra la cookie activa de B,
   `/me` sigue devolviendo B y el refresh de A queda revocado.
2. `LogoutSelectorKeepsDedicatedCookieForRemainingConcurrentSessionAndClearsItOnLastLogout`:
   dos sesiones concurrentes del mismo navegador; al revocar una se conserva la
   cookie de la otra y al cerrar la última se limpia.
3. `RevocationEndpointClearsUnreadableDedicatedCookieWithoutReusingTheRevokedSession`:
   cookie manipulada; la revocación por API elimina la cookie inválida y la
   sesión/refresh revocados no se reutilizan.

Antes de la corrección, la prueba 1 fallaba al detectar el borrado de la cookie
de B y la prueba 3 fallaba porque no se emitía el borrado de la cookie ilegible.
Con la corrección pasan las tres.

## 5. Pendientes de coordinación

- [`consulta-dev2-g2-web-scopes.md`](./consulta-dev2-g2-web-scopes.md): decisión
  de DEV2 sobre `identity.api`/`deportiva.api` para `g2-web`.
- [`consulta-dev2-dev5-openapi-cookie.md`](./consulta-dev2-dev5-openapi-cookie.md):
  decisión DEV2/DEV5 sobre `cookieAuth.name`/descripción en OpenAPI.
- D-022/T090: sigue pendiente de aceptación formal; no se modifica.
