# Candidato integrado final G1 Identity 2.0.0 — validación DEV1

> **Documento del candidato `0c65e54` (2026-12-14).** La integración local definitiva basada en la común `42cf501` y con PR17/PR30 actualizados se valida en [`validacion-integracion-definitiva.md`](./validacion-integracion-definitiva.md). Este documento se conserva como evidencia histórica del candidato previo.

- **Fecha**: 2026-12-14
- **Rama del candidato (checkpoint publicado)**: `dev1/integracion-g1-2.0.0-final-evidence@693551d`
- **Rama de trabajo**: `dev1/integracion-g1-2.0.0-final-evidence`
- **Código heredado validado**: `4ed511b7cb9a2986274445b36312a0269fcaa976`
- **Commit de implementación del diseño C**: `1bbfa75fa487b36f6d6115e08aff218fda71d4bb`
- **Base común verificada**: `42cf501` (`origin/001-g1-identidad-contrato-mock`)
- **SDK**: `10.0.405` · **runtime**: `10.0.16`
- **Estado**: candidato técnico con conformidad DEV2 al logout, al fixture y al diseño C. Sin PR definitiva, sin fusionar PR17/PR30 y con **T090 abierta**. **T083 sigue abierta hasta la regresión definitiva.**

## Composición integrada

| Origen | SHA | Contenido |
| --- | --- | --- |
| Común | `42cf501` | PR39/PR40 de DEV4: autorización, auditoría y prueba D-022 |
| DEV1 composición | `29eca19` | `ConfigureIdentityHost`, `UseMiddlewaresAsync`, inicialización única y G1.Smart |
| DEV1 candidato | `5a03e95` | Integración PR17 + PR30 sobre la común `6c431d9` |
| DEV1 validación | `0043e60` | Aislamiento Production, T064 `request_uri`, T065 docs y parche 10.0.16 |
| DEV2 | `0ea1569` | OAuth/OIDC, audiencias, sesiones y permisos directos |
| DEV3 | `5d0d486` | `UserPermissionAssignment` y endpoints intergrupales |
| DEV4 | `9ae72a6` | Políticas por audiencia, tipos de token y auditoría |
| DEV5 | `a5c9a3f` | Contrato 2.0.0, selector y corrección del fixture E2E |
| T090 / D-022 | `018afae` | Prueba integrada con permiso vigente y refresh real |

Merges de integración:

- `06b70ce`: `0043e60` + `018afae`. **Sin conflictos textuales.**
- `66a3c35`: composición real en los fixtures de refresh/selector y detección explícita de 5xx.
- `4ed511b`: corrección del antiforgery de logout con la cookie ya autenticada. **Conforme DEV2 (2026-12-14).**
- `693551d`: publicación de evidencias y solicitudes de revisión de DEV2.
- Diseño C de `/me`: cookie de sesión dedicada `__Host-g1.api-session`, independiente de la cookie SSO. **Conforme DEV2 (2026-12-14).**

## Cambios de integración DEV1

| Archivo | Cambio |
| --- | --- |
| `tests/G1.Identity.ContractTests/TokenValidationTests.cs` | `OidcHost` usa `AddIdentityHostAuthentication()` y `G1.Smart`; se elimina la réplica manual del esquema y la política `MeUser` duplicada. |
| `tests/G1.Identity.E2E/SelectorHostFixture.cs` | El fixture usa `AddIdentityHostAuthentication()`; no duplica `AddCookie`/`AddMockPersona`. |
| `tests/G1.Identity.E2E/ModuleClientSelectorSpecs.cs` | Comprueba que la navegación a `/connect/authorize` no devuelve 500. |
| `tests/G1.Identity.E2E/TokenStorageSpecs.cs` | Misma comprobación en el flujo de almacenamiento vacío. |
| `src/G1.Identity.Mock/Auth/RestoreLogoutConfirmationRequestHandler.cs` | Autentica la cookie antes de validar antiforgery para que GET y POST usen la misma identidad. **CONFORME DEV2 (2026-12-14).** |
| `src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs` | Diseño C: cookie dedicada `__Host-g1.api-session` con `sub`/`sid`, validación contra `ISessionService` y cierre en logout/revocación. |

No se modifican políticas de DEV4, `ClaimsTransformation` de DEV2 ni `UserPermissionAssignment` de DEV3. No se alteran aserciones existentes; las nuevas comprobaciones son adicionales.

## Resultados

| Comprobación | Resultado |
| --- | --- |
| `git fetch --prune` y HEAD reales | Verificados |
| Build Release | **0 avisos / 0 errores** |
| `dotnet test --solution G1.Identity.slnx` (Chromium) | **459 total, 452 correctos, 7 omitidos, 0 fallos** |
| ContractTests completo | **423 total, 422 correctos, 1 omitido, 0 fallos** |
| CompatibilityTests | **8/8** |
| `SmartAuthenticationTests` | **6/6** |
| `RefreshTokenFlowTests` + `TokenValidationTests` | **19/19** |
| `AuthorizationTests` + `AuditTests` | **32/32** |
| E2E Chromium | **28 total, 22 correctos, 6 omitidos, 0 fallos** |
| E2E Firefox (varias ejecuciones) | **28 total, 22 correctos, 6 omitidos, 0 fallos** |
| Matriz HTTP T083 | **34/34 casos contractuales** ([script](../../scripts/validate-t083.sh), [salida](./evidencias/t083-34-34.txt)) |
| Auditoría NuGet | **Sin paquetes vulnerables** |
| Redocly v1 y v2 | Válidos; 5 avisos preexistentes en cada uno |
| `check-openapi-2.0.sh` | **4/4 cambios conocidos** por regla y operación |
| `export-openapi.sh all` | Contrato, copia incrustada y runtime equivalentes |
| `check-openapi-breaking.sh` | Sin cambios incompatibles frente a la común |
| `git diff --check` | OK |
| T061 (rendimiento) | **1/1** con host local y `G1_ME_ORIGIN` |
| `AuthorizationFlowSpecs` | **6/6** ejecutadas por separado con host real y callback local |

La matriz E2E incluye las pruebas de accesibilidad del selector y, con `G1_RUN_SELECTOR_ERROR_A11Y=1`, los documentos de error 400/403/503. Las 6 pruebas omitidas en la ejecución estándar son `AuthorizationFlowSpecs`, que exigen `G1_OIDC_ORIGIN`/`G1_ME_ORIGIN`. Se ejecutaron **6/6 por separado** contra el host local y un callback HTTPS local; se separaron porque el rate limit de `/connect/authorize` es de 5 peticiones por minuto y un único proceso agota la ventana. T061 también se ejecutó **1/1** con `G1_ME_ORIGIN`, un access token real y `SSL_CERT_FILE` apuntando al certificado de desarrollo.

## T083 — matriz HTTP

Evidencia reproducible: [`scripts/validate-t083.sh`](../../scripts/validate-t083.sh) ejecuta el host y la matriz; la salida completa está en [`evidencias/t083-34-34.txt`](./evidencias/t083-34-34.txt). El script usa secretos locales por entorno, no versionados.

Se ejecutaron **34 comprobaciones** con tokens reales emitidos por el host:

- `/me`: 15 casos (anónimo, Bearer inválido, audiencias de módulo, tokens de servicio, audiencia `identity-api`, ID token, Bearer con cookie presente y cookie de sesión dedicada).
- Verificación G3: 8 casos.
- Contactos G4: 6 casos.
- Delegaciones G2/G3: 5 casos.

Resultado: **34/34**. El caso A35 exige `200` y `sid` con la cookie dedicada `__Host-g1.api-session`. Se confirman las correcciones de DEV4:

- `/me` con audiencia de módulo → `401`.
- `/me` con `g3-service`/`g4-service` y `identity-api` → `403`.
- Verificación/contactos con audiencia incorrecta → `401`.
- Delegación con token de servicio → `403` (identidad de servicio, no tutor); delegación con token de usuario y audiencia incorrecta → `401`.

**Cookie-only `/me` resuelto con el diseño C:** la cookie SSO no incorpora `sid`. La cookie dedicada `__Host-g1.api-session` se emite al autorizar, viaja con `sub`/`sid` y se valida contra `ISessionService`. El análisis, los puntos de emisión/validación/cierre y las decisiones pendientes están en [`analisis-me-cookie-sid.md`](./analisis-me-cookie-sid.md). Las 33 comprobaciones originales se conservan y A35 es obligatoria.

## D-022

La prueba `PermissionRevocationKeepsIssuedJwtAndSessionButNewEmissionAndMeExcludePermission` pasa con el permiso vigente `identity.users.lookup`:

- El JWT anterior conserva el claim y sigue aceptado por `/me`.
- La nueva emisión por refresh excluye el permiso revocado.
- La sesión y el refresh rotado siguen activos.
- La revocación es de permiso, no de sesión.

**T090 sigue abierta** hasta la revisión de DEV2 y la aceptación formal de D-022.

## Ausencia de permisos derivados de roles y duplicidades DI

- `PermissionPolicies.IsGranted` solo consulta `Constants.Claims.Permissions`; no infiere permisos de roles.
- `QueryActivePermissionsAsync` lee exclusivamente `UserPermissionAssignments` con `RevokedAtUtc == null`.
- `RolesAloneNeverGrantPermissionsToAnApi` y las pruebas de emisión cubren la regresión.
- El host real, `OidcHost` y `SelectorHostFixture` llaman una sola vez a `ConfigureIdentityHost()` y `AddIdentityHostAuthentication()`; no hay `AddCookie`/`AddMockPersona` duplicados en la composición integrada.

## Estado de tareas

| Tarea | Estado | Observación |
| --- | --- | --- |
| T064 | Parcial | `RealRequestUriFlowTests` (2/2) integrado; falta la revisión final formal del diff. |
| T065 | Parcial | Quickstart, guía, README y trazabilidad SC actualizados a la suite vigente y T083 34/34; falta el recorrido cronometrado de 15 minutos y la revisión de exactitud. |
| T078 | Validada | oasdiff 1.43.0 fijado; 4/4 cambios esperados; sin cambios inesperados. Pendiente de cierre formal. |
| T083 | 34/34 contractual; abierta | Cookie-only `/me` resuelto con el diseño C; DEV2 mantiene T083 abierta hasta la regresión definitiva y faltan DEV4/DEV5. La evidencia 34/34 está versionada. |
| T088 | Candidata a cierre | Políticas y auditoría de DEV4; 32/32 pruebas de autorización/auditoría. |
| T089 | Candidata a cierre | Auditoría minimizada; `AuditTests` 2/2. |
| T090 | Abierta | D-022 pasa; falta revisión DEV2 y aceptación formal. |
| T093 | Bloqueada | Depende de T083, T090 y de las conformidades DEV2/DEV4/DEV5. |

## Conformidades y revisiones

Registro completo y firmas pendientes: [`conformidades-candidato-final.md`](./conformidades-candidato-final.md).

| Elemento | DEV1 | DEV2 | DEV4/DEV5 | Estado |
| --- | --- | --- | --- | --- |
| Candidato `3ba9b13` / código `4ed511b` | **Conforme**: build y pruebas | Pendiente | Pendiente | Candidato técnico |
| `AddIdentityHostAuthentication()` en fixtures (`66a3c35`) | **Conforme**: 19/19 refresh y 6/6 smart | **CONFORME** (2026-12-14); se conserva la versión integrada | No aplica | Aceptado |
| `RestoreLogoutConfirmationRequestHandler.cs` | **Conforme**: 21/21 logout y suite de contrato | **CONFORME** (2026-12-14) | No aplica | Aceptado |
| `/me` cookie-only: diseño C | **Conforme**: 11/11 pruebas dedicadas y A35 | **CONFORME al diseño** (2026-12-14) | No aplica | Implementado; quedan decisiones de detalle |
| T083 34/34 | **Conforme**: script y salida | **Abierta** hasta la regresión definitiva | Pendiente de aceptación | Matriz validada, no cerrada |
| D-022 / T090 | **Conforme**: prueba 1/1 | Pendiente de aceptación formal | No aplica | T090 abierta |

## Pendiente

- Confirmación de DEV2/DEV3 sobre las decisiones de detalle del diseño C ([análisis](./analisis-me-cookie-sid.md)).
- Revisión de DEV4/DEV5 del candidato y de la matriz T083.
- Aceptación formal de D-022/T090 (no recibida).
- Revisión de exactitud de las docs actualizadas y recorrido cronometrado de 15 minutos (T065).
- No se declara conformidad 2.0.0 completa ni se cierran tareas en `tasks.md`.
