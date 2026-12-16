# Validación de la integración definitiva G1 Identity 2.0.0

- **Fecha**: 2026-12-16
- **Rama local**: `dev1/integracion-g1-2.0.0-definitiva` (sin publicar)
- **Base común verificada**: `42cf501aca50b5796cf21f0450e0fd9f2fbeb0de`
  (`origin/001-g1-identidad-contrato-mock`)
- **Candidato de referencia**: `0c65e5461c5385018dae886cf519985fb7f54e96`
- **PR17 / DEV2**: `0ea1569859b7e5eee3ec28b2d69af304bf558c01`
- **PR30 / DEV5**: `a1fce8732f28eba6d706493b1462fa35133809ad`
- **DEV4**: `9ae72a64a847299accee24e9fa64cc416f149578`
- **DEV3**: `5d0d4861e065cbb859949f32318ab93e54c9441e`
- **Commit de código de esta integración**: `945eff7780e0bb3dfc1611344375530d96ddcebf`
- **SDK**: `10.0.405` · **runtime**: `10.0.16`
- **Estado**: integración local reproducible y validada. **No publicada, sin
  PR definitiva y sin fusionar PR17 ni PR30.**

## 1. Origen e integración

La rama se creó desde la última común verificada `42cf501` y se llevó por
fast-forward al candidato `0c65e54`. Después se integró la actualización de
PR30 (`a1fce87`, con `f790b19` y `a1fce87`) mediante el merge `b0a19da`.

HEADs comprobados antes de integrar:

| Rama / referencia | SHA | Integración |
| --- | --- | --- |
| `origin/001-g1-identidad-contrato-mock` | `42cf501` | Base común |
| `origin/dev2/authentication` / PR17 | `0ea1569` | Ancestro del candidato; sin cambios nuevos que reaplicar |
| `origin/dev5/contrato-2.0.0` / PR30 | `a1fce87` | Integrado en `b0a19da` |
| `origin/dev4/authz-audit` | `9ae72a6` | Ancestro de la común |
| `origin/dev3/users-persistence` | `5d0d486` | Ancestro de la común |
| `origin/dev1/integracion-g1-2.0.0-final-evidence` | `0c65e54` | Candidato de referencia |
| `origin/main` | `dac8e40` | No modificada |

Conflictos: **ninguno textual** al integrar el candidato y la actualización de
PR30. El auto-merge de `G1.Identity.ContractTests.csproj` conservó la copia de
`openapi.v2.yaml` y añadió `ClientRegistryContractTests.cs` sin sobrescribir
las entradas existentes. No se reaplicaron parches de DEV2/DEV5 ya presentes.

### Fixture de refresh y `MeUser`

El fixture de refresh (`RefreshTokenFlowTests` sobre `TokenValidationTests.OidcHost`)
reutiliza `ConfigureIdentityHost().AddIdentityHostAuthentication()` y `G1.Smart`
con la política `MeUser` del host real. No se añadieron duplicados de
`AddAuthentication`/`AddCookie`/`AddMockPersona` en ese fixture ni en
`SelectorHostFixture`.

## 2. Ajustes de esta integración

| Archivo | Cambio |
| --- | --- |
| `src/G1.Identity.Mock/Auth/SessionCookieAuthentication.cs` | Elimina `ShouldRenew` por petición y fija `SlidingExpiration = false`; la cookie dedicada no se reemite en `/me` ni en refresh OAuth. Añade `SignOutIfInactiveAsync`, que solo elimina la cookie si su sesión ya no está activa. |
| `src/G1.Identity.Mock/Endpoints/SessionEndpoints.cs` | Revocación individual, logout y revoke-all usan `SignOutIfInactiveAsync`; no se limpia una cookie de una sesión concurrente activa ni de otro usuario. |
| `tests/G1.Identity.ContractTests/DedicatedSessionCookieTests.cs` | Ampliado de 11 a 21 pruebas: límites temporal y absoluto, no reemisión, logout/revocación individual y global, sesiones concurrentes, aislamiento por usuario/navegador/sesión, no búsqueda por `browser_id`. |
| `docs/g1/analisis-g2-web-scopes.md` | Análisis de la discrepancia `g2-web` (`identity.api` vs `deportiva.api`); sin cambios de contrato/configuración. |
| `docs/g1/analisis-openapi-cookie-dedicada.md` | Revisión y propuesta concreta para documentar `__Host-g1.api-session` sin romper la clave `cookieAuth`; contrato sin modificar. |
| `docs/g1/analisis-me-cookie-sid.md` | Actualización con la decisión DEV3 de renovación/`browser_id` y el comportamiento real. |
| `docs/g1/conformidades-candidato-final.md` | Registro de conformidades expresamente comunicadas y revisión individual de tareas DEV4. |
| `docs/g1/evidencias/t083-34-34.txt` | Evidencia de la matriz T083 34/34 de esta rama. |

No se modificaron contratos, `IntegrationClients`, `appsettings`, políticas de
DEV4 ni `tasks.md`.

## 3. Resultados reales

| Comprobación | Resultado |
| --- | --- |
| Build Release | **0 avisos / 0 errores** |
| `G1.Identity.ContractTests` (suite completa) | **441 total, 440 correctos, 1 omitido (T061), 0 fallos** |
| `SmartAuthenticationTests` | **6/6** |
| `LogoutFlowTests` | **21/21** |
| `RefreshTokenFlowTests` | **17/17** |
| `DedicatedSessionCookieTests` | **21/21** |
| `AuthorizationTests` + `AuditTests` | **32/32** |
| `G1.Identity.CompatibilityTests` | **8/8** |
| `ClientRegistryContractTests` | Incluidas en la suite de contrato (PR30) |
| E2E Chromium (con `G1_RUN_SELECTOR_ERROR_A11Y=1`) | **28 total, 22 correctos, 6 omitidos (AuthorizationFlowSpecs), 0 fallos** |
| E2E Firefox (con `G1_RUN_SELECTOR_ERROR_A11Y=1`) | **28 total, 22 correctos, 6 omitidos (AuthorizationFlowSpecs), 0 fallos** |
| `AuthorizationFlowSpecs` | **6/6** ejecutadas por separado contra host real y callback HTTPS local |
| T061 `PerformanceTests` | **1/1** ejecutada por separado con `G1_ME_ORIGIN` y Bearer real |
| Matriz HTTP T083 | **34/34** ([evidencia](./evidencias/t083-34-34.txt)) |
| Redocly v1 / v2 | Válidos; 5 avisos preexistentes en cada uno |
| `check-openapi-2.0.sh` con oasdiff 1.43.0 | **4/4 cambios conocidos** |
| `export-openapi.sh check` | Contrato, copia incrustada y metadatos equivalentes |
| `check-openapi-breaking.sh` | Sin cambios incompatibles frente a la común |
| Auditoría NuGet | **Sin paquetes vulnerables** |

### Pruebas omitidas en la ejecución estándar

No se consideran superadas por omisión:

- Las 6 pruebas de `AuthorizationFlowSpecs` se omiten sin `G1_OIDC_ORIGIN`/`G1_ME_ORIGIN`;
  se ejecutaron **6/6** por separado con el host real, callback HTTPS local y
  reinicio de host entre pruebas para no agotar el rate limit de
  `/connect/authorize`.
- T061 se omite en la suite sin `G1_ME_ORIGIN`; se ejecutó **1/1** con un access
  token real y el certificado de desarrollo en `SSL_CERT_FILE`.

El resto de omisiones de E2E se eliminó ejecutando con
`G1_RUN_SELECTOR_ERROR_A11Y=1`; no quedan pruebas de accesibilidad omitidas.

## 4. Revisión individual de tareas DEV4 y bloqueos

| Tarea | Revisión individual | Estado |
| --- | --- | --- |
| T088 | `PermissionPolicies.cs` aplica permisos de servicio por audiencia, rechaza tokens de servicio en endpoints de usuario, deniega por defecto y conserva la validación de sesión. `AuthorizationTests` forma parte de **32/32** junto a `AuditTests`; DEV4 dio conformidad en políticas. | Evidencia conforme; cierre formal pendiente de documentación de equipo |
| T089 | `AuditService.cs` registra eventos de verificación/delegación/contactos sin tokens ni PII innecesaria; `AuditTests` **2/2** dentro de **32/32**; DEV4 dio conformidad en auditoría. | Evidencia conforme; cierre formal pendiente de documentación de equipo |
| T090 | Las pruebas de autorización/auditoría pasan **32/32** y la prueba de semántica D-022 en `RefreshTokenFlowTests` pasa (permiso revocado: JWT anterior válido hasta `exp`, nueva emisión y `/me` sin permiso, sesión y refresh intactos). No se ha comunicado aceptación formal de D-022. | **Abierta** hasta aceptación formal de D-022 |
| T083 | Matriz completa **34/34** y regresión definitiva documentada en este informe. | **Abierta** hasta cierre formal; no se declara cerrada unilateralmente |
| T093 | Redocly, oasdiff, export, NuGet y regresión local ejecutados; la PR definitiva no se ha abierto ni publicado. | **Abierta** por dependencias y autorización de publicación |

## 5. Decisiones pendientes

1. **G2-web scopes (`identity.api` vs `deportiva.api`)**: discrepancia entre
   contrato/especificación y runtime/guía. Propuesta concreta en
   [`analisis-g2-web-scopes.md`](./analisis-g2-web-scopes.md); requiere decisión
   de DEV2 antes de tocar contratos o configuración.
2. **OpenAPI de la cookie dedicada**: actualmente `cookieAuth.name` es
   `__Host-g1.session` y no describe `__Host-g1.api-session`. Propuesta para
   conservar la clave `cookieAuth` y actualizar nombre/descripción en
   [`analisis-openapi-cookie-dedicada.md`](./analisis-openapi-cookie-dedicada.md);
   requiere coordinación con DEV2/DEV5.
3. **D-022 / T090**: falta aceptación formal expresa; T090 sigue abierta.
4. **T083/T093**: no se cierran en esta integración local; la publicación y la
   PR definitiva esperan autorización expresa.
