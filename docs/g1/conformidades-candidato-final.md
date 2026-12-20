# Conformidades y decisiones — G1 Identity 2.0.0

- **Fecha**: 2026-12-20
- **Candidato de referencia**: `0c65e54` (`dev1/integracion-g1-2.0.0-final-evidence`)
- **Rama local de integración**: `dev1/integracion-g1-2.0.0-definitiva`
- **Base común verificada**: `42cf501` (`origin/001-g1-identidad-contrato-mock`)
- **Corrección de logout OIDC integrada**: `47d3244` (merge `fc53be6`)
- **Estado global**: integración local validada y preparada para publicación. Quedan pendientes la conformidad expresa de DEV2 sobre `47d3244`, el cierre conjunto DEV2/DEV4 de D-022 y los cierres formales de tareas.

## Conformidades expresamente comunicadas

| Área | Responsable | Comunicación | Fecha |
| --- | --- | --- | --- |
| Logout y antiforgery (`4ed511b`) | DEV2 | Conforme | 2026-12-14 / ratificado 2026-12-16 |
| Diseño de cookie dedicada `__Host-g1.api-session` | DEV2 | Conforme | 2026-12-14 / ratificado 2026-12-16 |
| Fixture de refresh `66a3c35` | DEV2 | Conforme; se conserva la versión integrada sin duplicar | 2026-12-14 |
| `browser_id` y renovación de sesión | DEV3 | Conforme | 2026-12-16 |
| Políticas y auditoría | DEV4 | Conforme | 2026-12-16 |
| Integración técnica de PR30 | DEV5 | Conforme; incluye `a1fce87` | 2026-12-16 |
| Scopes de `g2-web` | DEV2 | **Conforme**: exclusivamente `openid profile deportiva.api`, sin `identity.api` mientras D-019 siga pendiente | 2026-12-20 |
| `cookieAuth` en OpenAPI | DEV2 | **Conforme**: representa `__Host-g1.api-session`; la cookie SSO se documenta por separado (`ssoCookie`) | 2026-12-20 |
| Semántica de D-022 | DEV2 | **Conforme en semántica**; pendiente de cierre conjunto con DEV4 | 2026-12-20 |
| Corrección de logout OIDC `47d3244` | DEV2 | **Revisión solicitada tras publicar la rama**; conformidad expresa pendiente | — |
| D-022 / cierre formal T090 | DEV2 / DEV4 | **Pendiente de cierre conjunto**; no se declara cerrado | — |

## Decisiones de DEV2 aplicadas en el contrato 2.0.0 y la especificación

- `g2-web`: scopes `openid profile deportiva.api`, sin `email` ni `identity.api` mientras D-019 siga pendiente. Runtime y configuración de clientes ya lo excluían; se han alineado `spec.md`, `openapi.v2.yaml`, guía y pruebas.
- `cookieAuth`: en `openapi.v2.yaml` representa la cookie de sesión dedicada `__Host-g1.api-session`; la cookie SSO `__Host-g1.session` se documenta por separado como `ssoCookie`.
- `openapi.v1.yaml` se conserva sin cambios como contrato histórico.
- El cambio de nombre de cookie en `cookieAuth` se documenta como cambio incompatible de `oasdiff` (5 cambios intencionados), sin ocultarlo ni desactivar controles.
- D-019 sigue abierta.

## Revisión individual de tareas DEV4

| Tarea | Evidencia revisada | Conformidad | Estado |
| --- | --- | --- | --- |
| T088 | `PermissionPolicies.cs`, `AuthorizationTests` y matriz T083 | DEV4 conforme en políticas | Evidencia verde; cierre formal pendiente |
| T089 | `AuditService.cs`, `AuditTests` y eventos de logout/revocación | DEV4 conforme en auditoría | Evidencia verde; cierre formal pendiente |
| T090 | `AuthorizationTests`, `AuditTests` y prueba D-022 en `RefreshTokenFlowTests` | DEV2 conforme en semántica; cierre conjunto con DEV4 pendiente | **Abierta** |
| T083 | Matriz T083 34/34 y regresión definitiva | DEV2 solicitó publicar para revisar y ejecutar la regresión definitiva | **Abierta hasta aceptación formal** |
| T093 | Validación OpenAPI, oasdiff, NuGet y CI local; PR definitiva pendiente de autorización | No aplica todavía | **Abierta** |

## Decisiones ya resueltas

- **Renovación de la cookie**: conforme DEV3; sin `ShouldRenew` por petición, `SlidingExpiration = false` y autoridad del servidor sobre inactividad y absoluta.
- **Limpieza de cookie en logout/revocación**: solo se limpia si la sesión de la cookie ya no está activa.
- **`browser_id`**: conforme DEV3; claim firmado de comprobación, nunca clave de búsqueda.
- **Scopes `g2-web`**: decisión DEV2 2026-12-20; contrato/spec alineados.
- **`cookieAuth` OpenAPI**: decisión DEV2 2026-12-20; `cookieAuth` = cookie dedicada, SSO separada.

## Reglas

- No se declara conformidad no comunicada expresamente.
- La matriz reproducible no sustituye la suite del repositorio; los recuentos se reportan por separado.
- No se publica ni se fusiona ningún PR en esta fase sin autorización.
