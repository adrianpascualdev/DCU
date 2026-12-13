# `/me` con cookie — análisis y consulta a DEV2

- **Fecha**: 2026-12-13
- **Candidato**: `dev1/integracion-g1-2.0.0-final@3ba9b13` (código `4ed511b`)
- **Estado**: **sin cambio de autenticación**. Análisis preparado para decisión de DEV2.
- **Contrato afectado**: FR-011, `getCurrentIdentity` de `openapi.v2.yaml` y `MIGRATION-v2.md`.

## 1. Requisito contractual

`specs/001-g1-identidad-contrato-mock/spec.md:265`:

> **FR-011**: `/me` DEBE aceptar cookie de sesión o token Bearer según el modo configurado; la respuesta DEBE ser la misma en ambos casos.

`contracts/openapi.v2.yaml:768` declara `cookieAuth` y `bearerAuth` para `getCurrentIdentity`. `contracts/MIGRATION-v2.md:29` conserva la cookie para los endpoints de usuario.

## 2. Comportamiento actual

Con una cookie de persona válida y **sin** cabecera `Authorization`:

```text
GET /api/v1/identity/me
→ 401 identity.session.invalid
```

Reproducido con el host real en `Development` y con el flujo completo del selector. La matriz T083 lo registra como caso adicional (fuera de los 33 contractuales): `33/33` + `cookie-only /me: 401`.

## 3. Causa técnica

1. `MockPersonaAuthentication.BuildClaims` (`src/G1.Identity.Mock/Auth/MockPersonaAuthentication.cs:251`) construye el principal de la cookie con `sub`, `name`, `email_verified`, `phone_verified`, roles y permisos, pero **no añade `sid`**.
2. `SelectorEndpoints` (`src/G1.Identity.Mock/Endpoints/SelectorEndpoints.cs:251`) firma ese principal en la cookie; las propiedades incluyen `browser_id`, no `sid`.
3. `OidcEndpoints.AuthorizeAsync` (`src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs:89`) crea el `sessionId` **después** del selector, al procesar la autorización, y lo usa para `sessions.Create(...)` y para el principal de OpenIddict. La cookie del navegador no se vuelve a firmar con ese `sid`.
4. `IdentityEndpoints.ValidateActiveCallerSessionAsync` (`src/G1.Identity.Mock/Endpoints/IdentityEndpoints.cs:814-823`) exige `sub` y un `sid` que empiece por `ses_`. Sin `sid` devuelve `null` y `/me` responde `401 identity.session.invalid`.
5. El repositorio **afirma explícitamente** ese comportamiento en `IdentityEndpointsTests` (`missing_sid` → 401, líneas 464 y 530). No es un fallo accidental del test: es una decisión actual de la implementación.

## 4. Opciones (no implementadas)

| Opción | Cambio | Ventaja | Riesgo / decisión pendiente |
| --- | --- | --- | --- |
| A. Añadir `sid` a la cookie en `AuthorizeAsync` | Re-firmar la cookie con el `sessionId` recién creado | `/me` funciona con la cookie; cambio pequeño | Una cookie por navegador; la última autorización gana. Ambigüedad si hay varias sesiones/clientes. Afecta a logout y `browser_id`. |
| B. Resolver la sesión por `browser_id` cuando falta `sid` | `/me` usa `ISessionService.ListActiveForBrowser` | No cambia la cookie | Cambia la semántica de "sesión actual"; puede devolver una sesión distinta de la esperada. Requiere DEV2/DEV3. |
| C. Cookie de sesión dedicada con `sid` | Nueva cookie firmada al autorizar | Separa persona y sesión | Más cambios y migración de logout/antiforgery. |
| D. Documentar cookie-only `/me` como no soportado | Ajustar FR-011/OpenAPI o declarar el modo | Sin riesgo de autenticación | Incumple el contrato actual; requiere aceptación formal de DEV2/DEV1. |

## 5. Consulta expresa a DEV2

> Para el candidato `3ba9b13`, `/me` con cookie de persona devuelve `401 identity.session.invalid` porque el principal de cookie no contiene `sid` y `ValidateActiveCallerSessionAsync` lo exige. El contrato FR-011 y `openapi.v2.yaml` declaran `cookieAuth` para `/me`.
>
> ¿El mecanismo previsto es **añadir `sid` al principal de cookie** (por ejemplo, re-firmando la cookie en `AuthorizeAsync`), **resolver la sesión por `browser_id`/última sesión activa**, o **declarar cookie-only `/me` fuera del alcance** y ajustar el contrato?
>
> No se ha modificado la autenticación. Se solicita decisión y, si procede, la implementación correspondiente en la rama de DEV2.

## 6. Impacto

- **T083**: el caso cookie-only no forma parte de los 33 contractuales; la matriz sigue 33/33.
- **T093**: debe resolverse o aceptarse formalmente antes del cierre.
- **D-001**: la cookie de sesión sigue siendo un modo del contrato; este análisis no decide BFF/SPA.
