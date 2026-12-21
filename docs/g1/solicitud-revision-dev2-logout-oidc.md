# Solicitud de revisión a DEV2 — corrección del logout OIDC

- **Fecha**: 2026-12-17
- **Rama local**: `dev1/integracion-g1-2.0.0-definitiva` (sin publicar)
- **Integración**: `fc53be675f070eb4042e41415358edbc83aec87a`
- **Corrección revisada**: `47d32447cddcbb0a797d0fe5e0291e3b4085cddf`
- **Ámbito**: `src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs` (`CompleteLogoutAsync`) y `src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs` (`SignOutIfInactiveAsync`).
- **Estado**: cambio integrado en la rama local; **conformidad DEV2 pendiente**.

## 1. Problema anterior

`OidcEndpoints.CompleteLogoutAsync` limpiaba la cookie dedicada
`__Host-g1.api-session` con la condición:

```csharp
if (closeBrowser
    || string.Equals(dedicatedSessionId, pending.SessionId, StringComparison.Ordinal))
{
    await SessionCookieAuthentication.SignOutAsync(context);
}
```

Cuando en el mismo navegador habían iniciado sesión dos personas (A y B), la
cookie SSO podía pertenecer a A y la cookie dedicada activa a la sesión de B. Al
cerrar la última sesión de A, `closeBrowser` era `true` y el logout de A borraba
también la cookie dedicada de B aunque la sesión B siguiera activa. El mismo
patrón afectaba a otros cierres basados en `closeBrowser` sin comprobar la
sesión de la propia cookie.

Además, si la cookie dedicada no se podía descifrar o validar,
`SignOutIfInactiveAsync` retornaba sin emitir su borrado, dejándola en el
navegador aunque el servidor la rechazara.

## 2. Cambio aplicado

- `CompleteLogoutAsync` ya no captura `dedicatedSessionId` ni usa
  `closeBrowser || sid == pending.SessionId` para la cookie dedicada.
- Después de revocar la sesión OIDC pendiente, llama a
  `SessionCookieAuthentication.SignOutIfInactiveAsync(context)`.
- `SignOutIfInactiveAsync`:
  - localiza la sesión exclusivamente por `sid` dentro de las sesiones activas
    del `sub` del principal; no usa `browser_id` como clave de búsqueda;
  - si la autenticación falla (cookie ilegible, caducada, manipulada o sesión
    rechazada), emite su borrado idempotente sin autenticar la petición;
  - si autentica, vuelve a consultar `ISessionService.ListActive` para no
    conservar una sesión revocada a partir de un resultado cacheado de la
    misma petición;
  - solo borra la cookie si su propia sesión ya no está activa, preservando
    sesiones concurrentes activas del mismo navegador u otro usuario.
- `browser_id` sigue siendo únicamente el claim firmado de comprobación de
  navegador validado tras resolver el `sid`.
- No se modifica `RestoreLogoutConfirmationRequestHandler`, antiforgery,
  `closeBrowser`, la revocación ni el cierre de las sesiones OpenIddict/SSO.
- No se modifican OpenAPI, configuración de clientes ni `tasks.md`.

### Diff exacto de producción de `47d3244`

```diff
diff --git a/src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs b/src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs
--- a/src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs
+++ b/src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs
@@ -109,13 +109,17 @@ internal static async Task SignOutIfInactiveAsync(HttpContext context)
                 .ConfigureAwait(false);
             if (!authentication.Succeeded || authentication.Principal is null)
             {
-                // Un fallo de validación ya ha rechazado y borrado la cookie en OnValidatePrincipal.
+                // La cookie no se pudo descifrar, había caducado o su sesión ya fue
+                // rechazada. Borrarla es idempotente y no reutiliza ninguna sesión revocada.
+                await SignOutAsync(context).ConfigureAwait(false);
                 return;
             }

             var userId = authentication.Principal.FindFirst(Constants.Claims.Subject)?.Value;
             var sessionId = authentication.Principal.FindFirst(Constants.Claims.SessionId)?.Value;
             var sessions = context.RequestServices.GetService<ISessionService>();
+            // La autenticación del esquema puede venir cacheada de esta misma petición;
+            // se consulta de nuevo el almacén para no conservar una sesión ya revocada.
             if (sessions is null
                 || string.IsNullOrWhiteSpace(userId)
                 || string.IsNullOrWhiteSpace(sessionId)
diff --git a/src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs b/src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs
--- a/src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs
+++ b/src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs
@@ -421,12 +421,6 @@ private static async Task<IResult> UserInfoAsync(HttpContext context)
                 return TypedResults.BadRequest();
             }

-            var dedicatedSessionId = (await context.AuthenticateAsync(Constants.SessionCookie.Scheme)
-                    .ConfigureAwait(false))
-                .Principal?
-                .FindFirst(Constants.Claims.SessionId)?
-                .Value;
-
             var revoked = string.IsNullOrWhiteSpace(pending.BrowserId)
                 ? sessions.Revoke(pending.UserId, pending.SessionId, Constants.Sessions.LogoutReason)
                 : sessions.RevokeForBrowser(
@@ -441,11 +435,9 @@ private static async Task<IResult> UserInfoAsync(HttpContext context)

             var closeBrowser = !string.IsNullOrWhiteSpace(pending.BrowserId)
                 && sessions.ListActiveForBrowser(pending.UserId, pending.BrowserId).Count == 0;
-            if (closeBrowser
-                || string.Equals(dedicatedSessionId, pending.SessionId, StringComparison.Ordinal))
-            {
-                await SessionCookieAuthentication.SignOutAsync(context).ConfigureAwait(false);
-            }
+            // La cookie dedicada solo se limpia si su propia sesión ya no está activa.
+            // Cerrar la sesión SSO de A no debe borrar una cookie dedicada activa de B.
+            await SessionCookieAuthentication.SignOutIfInactiveAsync(context).ConfigureAwait(false);

             if (string.IsNullOrWhiteSpace(request.PostLogoutRedirectUri))
             {
```

El commit `47d3244` incluye además el archivo de pruebas
`tests/G1.Identity.ContractTests/DedicatedSessionCookieTests.cs` con las tres
regresiones descritas y los documentos de coordinación de la rama de corrección.

## 3. Pruebas de regresión nuevas

En `tests/G1.Identity.ContractTests/DedicatedSessionCookieTests.cs`:

1. `LogoutOfPersonaADoesNotClearActiveDedicatedCookieOfPersonaB`
   - Cambio de persona en el mismo navegador.
   - Cierre de la sesión de A con cookie dedicada activa de B presente al
     completar la confirmación.
   - Se conserva la cookie de B, `/me` devuelve B y el refresh de A queda
     revocado.

2. `LogoutSelectorKeepsDedicatedCookieForRemainingConcurrentSessionAndClearsItOnLastLogout`
   - Dos sesiones concurrentes del mismo navegador.
   - Al revocar una sesión se conserva la cookie de la otra; al cerrar la última
     se elimina y `/me` rechaza la cookie.

3. `RevocationEndpointClearsUnreadableDedicatedCookieWithoutReusingTheRevokedSession`
   - Cookie dedicada manipulada.
   - La revocación limpia la cookie ilegible y la sesión/refresh revocados no
     pueden reutilizarse.

Antes de la corrección, las pruebas 1 y 3 fallaban contra `98c73a9`; con
`47d3244` pasan las tres.

## 4. Resultados de la validación integrada

| Comprobación | Resultado |
| --- | --- |
| Build Release | **0 avisos / 0 errores** |
| `DedicatedSessionCookieTests` | **24/24** |
| `LogoutFlowTests` | **21/21** |
| `SessionEndpointTests` | **7/7** |
| `SessionTests` | **11/11** |
| `SmartAuthenticationTests` | **6/6** |
| `G1.Identity.ContractTests` completa | **447 total, 446 correctos, 1 omitido (T061), 0 fallos** |
| T061 ejecutada aparte | **1/1** |
| `G1.Identity.CompatibilityTests` | **8/8** |
| E2E Chromium | **28/22/6/0**; `AuthorizationFlowSpecs` omitidas en esa ejecución y ejecutadas aparte **6/6** |
| E2E Firefox | **28/22/6/0** |
| Matriz T083 | **34/34** |
| Redocly v1/v2 | Válidos; 5 avisos preexistentes en cada uno |
| oasdiff 1.43.0 | **4/4 cambios conocidos** |
| Export OpenAPI | Equivalente |
| Auditoría NuGet | Sin paquetes vulnerables |

## 5. Solicitud expresa a DEV2

> Se solicita revisión y conformidad de DEV2 sobre la corrección de logout OIDC
> integrada en `fc53be6` (corrección `47d3244`). Confirmad que:
>
> 1. reutilizar `SignOutIfInactiveAsync` en `CompleteLogoutAsync` es correcto y
>    evita borrar cookies dedicadas de otras sesiones activas;
> 2. la comprobación exclusiva por `sid` y el uso de `browser_id` como claim de
>    comprobación son correctos;
> 3. el borrado idempotente de cookies ilegibles/caducadas no abre ningún
>    bypass ni permite reutilizar sesiones revocadas;
> 4. no se debilitan las garantías de antiforgery ni el logout RP-initiated;
> 5. las tres pruebas de regresión cubren el problema y no existe una
>    alternativa preferida en DEV2.

Hasta recibir esa conformidad, el cambio permanece en la rama local y no se
publica ni se abre PR.
