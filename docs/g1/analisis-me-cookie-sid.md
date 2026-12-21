# `/me` con cookie — análisis y decisión de DEV2

- **Fecha**: 2026-12-14 · actualizado 2026-12-16
- **Candidato base**: `dev1/integracion-g1-2.0.0-final-evidence@693551d`
- **Estado**: **diseño C aceptado por DEV2 e implementado**. Renovación y vínculo `browser_id` conformes por DEV3 (2026-12-16). La cookie SSO no se modifica.
- **Contrato afectado**: FR-011, `getCurrentIdentity` de `openapi.v2.yaml` y `MIGRATION-v2.md`.

## 1. Requisito contractual

`specs/001-g1-identidad-contrato-mock/spec.md:265`:

> **FR-011**: `/me` DEBE aceptar cookie de sesión o token Bearer según el modo configurado; la respuesta DEBE ser la misma en ambos casos.

`contracts/openapi.v2.yaml:768` declara `cookieAuth` y `bearerAuth` para `getCurrentIdentity`. `contracts/MIGRATION-v2.md:29` conserva la cookie para los endpoints de usuario.

## 2. Comportamiento histórico (candidato `3ba9b13`)

Con una cookie de persona válida y **sin** cabecera `Authorization`:

```text
GET /api/v1/identity/me
→ 401 identity.session.invalid
```

Reproducido con el host real en `Development` y con el flujo completo del selector. La matriz T083 lo registró como caso adicional (fuera de los 33 contractuales): `33/33` + `cookie-only /me: 401`.

### Causa técnica

1. `MockPersonaAuthentication.BuildClaims` construye el principal de la cookie SSO con `sub`, `name`, `email_verified`, `phone_verified`, roles y permisos, pero **no añade `sid`**.
2. `SelectorEndpoints` firma ese principal en la cookie; las propiedades incluyen `browser_id`, no `sid`.
3. `OidcEndpoints.AuthorizeAsync` crea el `sessionId` **después** del selector, al procesar la autorización, y lo usa para `sessions.Create(...)` y para el principal de OpenIddict. La cookie SSO no se vuelve a firmar con ese `sid`.
4. `IdentityEndpoints.ValidateActiveCallerSessionAsync` exige `sub` y un `sid` que empiece por `ses_`. Sin `sid` devuelve `null` y `/me` responde `401 identity.session.invalid`.

## 3. Decisión de DEV2: diseño C

DEV2 revisó el candidato remoto `693551d` y aprobó una **cookie de sesión dedicada de G1**, vinculada explícitamente a un `sid` e **independiente de la cookie SSO**.

### Alternativas descartadas

| Opción | Motivo de descarte |
| --- | --- |
| A. Re-firmar la cookie SSO con `sid` | Mezcla persona y sesión; una cookie por navegador; la última autorización pisa la sesión anterior. |
| B. Resolver por `browser_id` | Resolución arbitraria de sesión; puede devolver una sesión distinta de la esperada. |
| D. Declarar cookie-only fuera de alcance | Incumple FR-011 y el `cookieAuth` del contrato. |

## 4. Implementación (diseño C)

| Punto | Archivo | Comportamiento |
| --- | --- | --- |
| Emisión | `src/G1.Identity.Mock/Endpoints/OidcEndpoints.cs` (`AuthorizeAsync`) | Tras `sessions.Create(...)`, se firma la cookie dedicada `__Host-g1.api-session` con `sub`, `sid` y el vínculo `browser_id` de la sesión. |
| Validación | `src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs` (`OnValidatePrincipal`) | Se exige `sub` + `sid` con prefijo `ses_`; se busca **por `sid`** en `ISessionService`; se comprueba que la sesión está activa y que el `browser_id` firmado coincide con el de la sesión. |
| Selección | `src/G1.Identity.Mock/BuilderExtensions.cs` | Con `Authorization` presente se valida Bearer, sin fallback; si no, cookie dedicada; si no, cookie SSO. La cookie SSO sola sigue rechazándose en `/me` por falta de `sid`. |
| Cierre | `OidcEndpoints` y `SessionEndpoints` | Se elimina la cookie dedicada solo cuando su sesión deja de estar activa: logout, revocación individual o revoke-all. Si la cookie apunta a otra sesión concurrente activa, se conserva. |
| Renovación | `SessionCookieAuthentication` | `ShouldRenew` no se activa y `SlidingExpiration = false`: no se reemite en cada `/me` ni en refresh OAuth. El ticket se emite con la expiración absoluta de la sesión y el servidor controla inactividad y absoluta. |
| Almacén | `ISessionService` | Se reutiliza el almacén existente; no se crea un segundo almacén de sesiones. |

Atributos de la cookie: `Secure` siempre, `HttpOnly`, `SameSite=Lax`, `Path=/`, prefijo `__Host-`, ámbito de sesión del navegador. Sin tokens OAuth en almacenamiento del navegador.

### Garantías

- Vinculación explícita a `sid` y `sub`; no se resuelve por `browser_id`.
- La cookie SSO no se sobrescribe ni se re-firma con `sid`.
- Un `Authorization` inválido acompañado de cookie válida devuelve `401`, sin fallback.
- Las políticas de audiencia de DEV4 no se alteran; los permisos siguen sin inferirse de roles.
- La expiración y la revocación las decide el servidor en cada petición.

## 5. Cobertura añadida

`tests/G1.Identity.ContractTests/DedicatedSessionCookieTests.cs`:

- `/me` con cookie válida → `200`.
- Equivalencia cookie/Bearer para la misma sesión.
- Cookie SSO sin cookie dedicada → `401`.
- Sesión revocada o expirada → `401`.
- Cookie manipulada → `401`.
- Aislamiento entre usuarios, mismos usuarios en navegadores distintos, clientes OAuth y sesiones concurrentes del mismo navegador.
- La validación no usa `ListActiveForBrowser` ni alguna búsqueda por `browser_id`.
- Ausencia de reemisión en `/me` y refresh OAuth; límites de inactividad y absoluto.
- Revocación individual y revoke-all conservan la cookie si su sesión sigue activa y la limpian si fue revocada.
- Bearer inválido con cookie válida → `401` sin fallback.
- Logout OIDC y revocación por API invalidan y limpian la cookie.

La matriz T083 incorpora el caso obligatorio **A35** (cookie-only `/me` con `sid`) y pasa a **34/34**.

## 6. Estado de las decisiones

| Decisión | Responsable | Estado |
| --- | --- | --- |
| Reflejar `__Host-g1.api-session` en la documentación pública/OpenAPI | DEV2 / DEV5 | **Pendiente de coordinación**; propuesta concreta en [`analisis-openapi-cookie-dedicada.md`](./analisis-openapi-cookie-dedicada.md). No se modificó el contrato. |
| Renovación de la cookie vs. expiración por inactividad | DEV2 / DEV3 | **Conforme DEV3 (2026-12-16)**. Implementado sin reemisión por petición, con expiración absoluta del ticket y control de inactividad/absoluta en servidor. |
| Limpieza en logout/revocación con sesiones concurrentes | DEV2 | Implementado: limpiar solo cuando la sesión de la cookie ya no está activa. |
| Vínculo `browser_id` en la cookie dedicada | DEV2 / DEV3 | **Conforme DEV3 (2026-12-16)**. Comprobación firmada adicional; nunca clave de búsqueda. |

## 7. Impacto

- **T083**: se conservan los 33 casos y se añade A35; la matriz queda **34/34**. T083 sigue abierta hasta la regresión definitiva.
- **T093**: sigue abierta; no se cierra mientras queden dependencias y la PR definitiva no se abra.
- **D-001**: la cookie de sesión sigue siendo un modo del contrato; este análisis no decide BFF/SPA.
