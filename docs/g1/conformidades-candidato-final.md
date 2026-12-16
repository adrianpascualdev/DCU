# Conformidades y decisiones — G1 Identity 2.0.0

- **Fecha**: 2026-12-16
- **Candidato de referencia**: `0c65e54` (`dev1/integracion-g1-2.0.0-final-evidence`)
- **Rama local de integración**: `dev1/integracion-g1-2.0.0-definitiva`
- **Commit de código validado**: `945eff7780e0bb3dfc1611344375530d96ddcebf`
- **Validación**: [`validacion-integracion-definitiva.md`](./validacion-integracion-definitiva.md)
- **Base común verificada**: `42cf501` (`origin/001-g1-identidad-contrato-mock`)
- **Estado global**: integración local validada; **T083 abierta hasta el cierre formal de la regresión definitiva**, T090 sin declarar aceptación de D-022, T093 abierta. Sin publicar ni fusionar PRs.

## Conformidades expresamente comunicadas

| Área | Responsable | Comunicación | Fecha |
| --- | --- | --- | --- |
| Logout y antiforgery (`4ed511b`) | DEV2 | Conforme | 2026-12-14 / ratificado 2026-12-16 |
| Diseño de cookie dedicada `__Host-g1.api-session` | DEV2 | Conforme | 2026-12-14 / ratificado 2026-12-16 |
| Fixture de refresh `66a3c35` | DEV2 | Conforme; se conserva la versión integrada sin duplicar | 2026-12-14 |
| `browser_id` y renovación de sesión | DEV3 | Conforme | 2026-12-16 |
| Políticas y auditoría | DEV4 | Conforme | 2026-12-16 |
| Integración técnica de PR30 | DEV5 | Conforme | 2026-12-16 |
| D-022 / aceptación formal de T090 | DEV2/DEV4 | **No comunicada expresamente**; no se declara | — |

## Revisión individual de tareas DEV4

| Tarea | Evidencia revisada | Conformidad | Estado |
| --- | --- | --- | --- |
| T088 | `PermissionPolicies.cs`, `AuthorizationTests` y matriz T083 | DEV4 conforme en políticas | Evidencia verde; no se declara cierre formal de la tarea |
| T089 | `AuditService.cs`, `AuditTests` y eventos de logout/revocación | DEV4 conforme en auditoría | Evidencia verde; no se declara cierre formal de la tarea |
| T090 | `AuthorizationTests`, `AuditTests` y prueba D-022 en `RefreshTokenFlowTests` | DEV4 conforme en políticas/auditoría; aceptación formal de D-022 no comunicada | **Abierta** |
| T083 | Matriz T083 34/34 y regresión definitiva en `validacion-integracion-definitiva.md` | DEV2 mantiene cierre pendiente de regresión definitiva | **Abierta hasta cierre formal** |
| T093 | Validación OpenAPI, oasdiff, NuGet y CI local; PR definitiva no abierta | No aplica todavía | **Abierta** |

## Decisiones pendientes de coordinación

| Decisión | Responsable | Propuesta / referencia |
| --- | --- | --- |
| Nombre de `__Host-g1.api-session` en OpenAPI sin romper `cookieAuth` | DEV2 / DEV5 | [`analisis-openapi-cookie-dedicada.md`](./analisis-openapi-cookie-dedicada.md). No se modifica contrato. |
| `g2-web`: `identity.api` frente a `deportiva.api` | DEV2 | [`analisis-g2-web-scopes.md`](./analisis-g2-web-scopes.md). No se modifica contrato ni configuración. |
| Aceptación formal de D-022 | DEV2 / DEV4 | T090 permanece abierta. |

## Decisiones resueltas por conformidad

- **Renovación de la cookie**: conforme DEV3; se elimina `ShouldRenew` en cada petición, `SlidingExpiration = false` y el servidor mantiene la autoridad de inactividad y absoluta.
- **Limpieza de cookie en logout/revocación**: se limpia solo si la sesión de la cookie ya no está activa; se conservan sesiones concurrentes activas.
- **`browser_id`**: conforme DEV3; se mantiene como claim firmado de comprobación y nunca como clave de búsqueda de sesiones.

## Reglas

- No se declara conformidad no comunicada expresamente.
- No se publica ni se fusiona ningún PR en este trabajo.
- La matriz reproducible no sustituye la suite del repositorio; los recuentos se reportan por separado.
