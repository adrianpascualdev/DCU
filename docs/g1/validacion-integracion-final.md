# Candidato integrado final G1 Identity 2.0.0 — validación DEV1

- **Fecha**: 2026-12-13
- **Rama del candidato (checkpoint)**: `dev1/integracion-g1-2.0.0-final@3ba9b13`
- **Rama de evidencia**: `dev1/integracion-g1-2.0.0-final-evidence`
- **Commit de código validado**: `4ed511b7cb9a2986274445b36312a0269fcaa976`
- **Base común verificada**: `42cf501` (`origin/001-g1-identidad-contrato-mock`)
- **SDK**: `10.0.405` · **runtime**: `10.0.16`
- **Estado**: candidato técnico integrado para revisión de DEV2, DEV4 y DEV5. Sin push, sin PR, sin fusionar PR17/PR30 y con **T090 abierta**.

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
- `4ed511b`: corrección del antiforgery de logout con la cookie ya autenticada.

## Cambios de integración DEV1

| Archivo | Cambio |
| --- | --- |
| `tests/G1.Identity.ContractTests/TokenValidationTests.cs` | `OidcHost` usa `AddIdentityHostAuthentication()` y `G1.Smart`; se elimina la réplica manual del esquema y la política `MeUser` duplicada. |
| `tests/G1.Identity.E2E/SelectorHostFixture.cs` | El fixture usa `AddIdentityHostAuthentication()`; no duplica `AddCookie`/`AddMockPersona`. |
| `tests/G1.Identity.E2E/ModuleClientSelectorSpecs.cs` | Comprueba que la navegación a `/connect/authorize` no devuelve 500. |
| `tests/G1.Identity.E2E/TokenStorageSpecs.cs` | Misma comprobación en el flujo de almacenamiento vacío. |
| `src/G1.Identity.Mock/Auth/RestoreLogoutConfirmationRequestHandler.cs` | Autentica la cookie antes de validar antiforgery para que GET y POST usen la misma identidad. **Pendiente de revisión DEV2.** |

No se modifican políticas de DEV4, `ClaimsTransformation` de DEV2 ni `UserPermissionAssignment` de DEV3. No se alteran aserciones existentes; las nuevas comprobaciones son adicionales.

## Resultados

| Comprobación | Resultado |
| --- | --- |
| `git fetch --prune` y HEAD reales | Verificados |
| Build Release | **0 avisos / 0 errores** |
| `dotnet test --solution` (equivalente CI, Chromium) | **446 total, 439 correctos, 7 omitidos, 0 fallos** |
| ContractTests completo | **410 total, 409 correctos, 1 omitido, 0 fallos** |
| CompatibilityTests | **8/8** |
| `SmartAuthenticationTests` | **6/6** |
| `RefreshTokenFlowTests` + `TokenValidationTests` | **19/19** |
| `AuthorizationTests` + `AuditTests` | **32/32** |
| E2E Chromium | **28 total, 22 correctos, 6 omitidos, 0 fallos** |
| E2E Firefox (varias ejecuciones) | **28 total, 22 correctos, 6 omitidos, 0 fallos** |
| Matriz HTTP T083 | **33/33 casos contractuales** ([script](../../scripts/validate-t083.sh), [salida](./evidencias/t083-33-33.txt)) |
| Auditoría NuGet | **Sin paquetes vulnerables** |
| Redocly v1 y v2 | Válidos; 5 avisos preexistentes en cada uno |
| `check-openapi-2.0.sh` | **4/4 cambios conocidos** por regla y operación |
| `export-openapi.sh all` | Contrato, copia incrustada y runtime equivalentes |
| `check-openapi-breaking.sh` | Sin cambios incompatibles frente a la común |
| `git diff --check` | OK |

La matriz E2E incluye las pruebas de accesibilidad del selector y, con `G1_RUN_SELECTOR_ERROR_A11Y=1`, los documentos de error 400/403/503. Las 6 pruebas omitidas son `AuthorizationFlowSpecs`, que exigen un proveedor OAuth externo (`G1_OIDC_ORIGIN`/`G1_ME_ORIGIN`). La prueba de rendimiento T061 también se omite sin `G1_ME_ORIGIN`.

## T083 — matriz HTTP

Evidencia reproducible: [`scripts/validate-t083.sh`](../../scripts/validate-t083.sh) ejecuta el host y la matriz; la salida completa está en [`evidencias/t083-33-33.txt`](./evidencias/t083-33-33.txt). El script usa secretos locales por entorno, no versionados.

Se ejecutaron **33 comprobaciones** con tokens reales emitidos por el host:

- `/me`: 14 casos (anónimo, Bearer inválido, audiencias de módulo, tokens de servicio, audiencia `identity-api`, ID token y Bearer con cookie presente).
- Verificación G3: 8 casos.
- Contactos G4: 6 casos.
- Delegaciones G2/G3: 5 casos.

Resultado: **33/33**. Se confirman las correcciones de DEV4:

- `/me` con audiencia de módulo → `401`.
- `/me` con `g3-service`/`g4-service` y `identity-api` → `403`.
- Verificación/contactos con audiencia incorrecta → `401`.
- Delegación con token de servicio → `403` (identidad de servicio, no tutor); delegación con token de usuario y audiencia incorrecta → `401`.

**Limitación adicional detectada:** `/me` con cookie de persona y sin `Authorization` devuelve `401 identity.session.invalid`. El principal de la cookie no contiene `sid`; la descripción del endpoint dice aceptar cookie o Bearer. No forma parte de los 33 casos contractuales. El análisis y la consulta a DEV2 están en [`analisis-me-cookie-sid.md`](./analisis-me-cookie-sid.md); no se ha cambiado la autenticación.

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
| T065 | Parcial | Quickstart, guía, README y trazabilidad SC actualizados a 410/409/1 y T083 33/33; falta el recorrido cronometrado de 15 minutos y la revisión de exactitud. |
| T078 | Validada | oasdiff 1.43.0 fijado; 4/4 cambios esperados; sin cambios inesperados. Pendiente de cierre formal. |
| T083 | 33/33 contractual; abierta | Queda la limitación cookie-only de `/me` y la aceptación formal de DEV2/DEV4. La evidencia 33/33 está versionada. |
| T088 | Candidata a cierre | Políticas y auditoría de DEV4; 32/32 pruebas de autorización/auditoría. |
| T089 | Candidata a cierre | Auditoría minimizada; `AuditTests` 2/2. |
| T090 | Abierta | D-022 pasa; falta revisión DEV2 y aceptación formal. |
| T093 | Bloqueada | Depende de T083, T090 y de las conformidades DEV2/DEV4/DEV5. |

## Conformidades y revisiones

Registro completo y firmas pendientes: [`conformidades-candidato-final.md`](./conformidades-candidato-final.md).

| Elemento | DEV1 | DEV2 | DEV4/DEV5 | Estado |
| --- | --- | --- | --- | --- |
| Candidato `3ba9b13` / código `4ed511b` | **Conforme**: build y pruebas | Pendiente | Pendiente | Candidato técnico |
| `AddIdentityHostAuthentication()` en fixtures | **Conforme**: 19/19 refresh y 6/6 smart | Pendiente de revisión | No aplica | Pendiente DEV2 |
| `RestoreLogoutConfirmationRequestHandler.cs` | **Conforme**: 19/19 logout y 410/409/1 | Pendiente; solicitud en [`solicitud-revision-dev2-logout.md`](./solicitud-revision-dev2-logout.md) | No aplica | Pendiente DEV2 |
| `/me` cookie-only `sid` | Análisis preparado; **sin cambio** | Pendiente de decisión | No aplica | Abierto |
| T083 33/33 | **Conforme**: script y salida | Pendiente de aceptación (T083 es DEV2) | Pendiente de aceptación | Matriz validada, no cerrada |
| D-022 / T090 | **Conforme**: prueba 1/1 | Pendiente de aceptación formal | No aplica | T090 abierta |

## Pendiente

- Revisión de DEV2 del ajuste `AddIdentityHostAuthentication()` y del fix de antiforgery de logout.
- Decisión de DEV2 sobre el `sid` en la cookie de `/me` ([análisis](./analisis-me-cookie-sid.md)).
- Revisión de DEV4/DEV5 del candidato y de la matriz T083.
- Revisión de exactitud de las docs actualizadas y recorrido cronometrado de 15 minutos (T065).
- No se declara conformidad 2.0.0 completa ni se cierran tareas en `tasks.md`.
