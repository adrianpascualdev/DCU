# Conformidades y decisiones — G1 Identity 2.0.0

- **Fecha**: 2026-12-20
- **Candidato de referencia**: `0c65e54` (`dev1/integracion-g1-2.0.0-final-evidence`)
- **Rama local de integración**: `dev1/integracion-g1-2.0.0-definitiva`
- **Base común verificada**: `42cf501` (`origin/001-g1-identidad-contrato-mock`)
- **Corrección de logout OIDC integrada**: `47d3244` (merge `fc53be6`)
- **Correcciones de revisión**: `9096075ce5f7ae7a7a4957141cb9259c072bbd6f`
- **Publicación técnica OpenAPI 2.0.0 / cierre DEV1**: `71173d4dc0e03c042bd37f1ae8f2a76cc73eb4d3` (T093/T064/T065 técnicamente completadas; evidencia en [`cierre-dev1-t093-t064-t065.md`](./cierre-dev1-t093-t064-t065.md))
- **Estado global**: correcciones de revisión sobre `661c02d` aplicadas y validadas localmente en `9096075`; runtime publica OpenAPI 2.0.0. DEV2/DEV5 dieron conformidad técnica sobre `661c02d`, sin declarar APPROVE definitivo. Quedan pendientes la nueva revisión de `9096075`, el cierre formal de T093/T064/T065, la conformidad formal de DEV4/equipo sobre D-022 y el cierre formal de tareas externas. **DEV2 ha registrado conformidad sobre D-022/T090** el 2026-12-20.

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
| D-022 / T090 | DEV2 | **Conforme sobre D-022/T090**: semántica y prueba D-022 validada; T090 no se cierra por DEV1 y queda pendiente su cierre formal con DEV4/equipo | 2026-12-20 |
| Revisión técnica de `661c02d`: corrección logout `47d3244`, cookie dedicada, sesiones concurrentes/refresh/revocación, T083 34/34 y semántica D-022 | DEV2 | **Conformidad técnica**; no es APPROVE definitivo ni cierre formal de tareas | 2026-12-20 |
| Revisión técnica de `661c02d`: integración `a1fce87`/`f790b19`, evidencias NVDA/E2E y validación frontend/compatibilidad/OAuth | DEV5 | **Conformidad técnica**; no es APPROVE definitivo ni cierre formal de tareas | 2026-12-20 |
| Correcciones de revisión `9096075`: emisión de `email`/`email_verified` por scope, booleano en userinfo, scopes `g3-web`/`g4-web`, `offline_access` `invalid_scope` y alineación de registro | DEV2 / DEV5 | **Revisión solicitada**; conformidad pendiente | — |
| Integración DEV2 `68b673f`/`c66a25e`: UserInfo GET/POST y alcance T052 | DEV2 / DEV1 | **Integrada** en la rama de PR #41 conservando autoría e historial; T052 permanece abierta | 2026-12-20 |

## Decisiones de DEV2 aplicadas en el contrato 2.0.0 y la especificación

- `g2-web`: scopes `openid profile deportiva.api`, sin `email` ni `identity.api` mientras D-019 siga pendiente. Runtime y configuración de clientes ya lo excluían; se han alineado `spec.md`, `openapi.v2.yaml`, guía y pruebas.
- `cookieAuth`: en `openapi.v2.yaml` representa la cookie de sesión dedicada `__Host-g1.api-session`; la cookie SSO `__Host-g1.session` se documenta por separado como `ssoCookie`.
- `openapi.v1.yaml` se conserva sin cambios como contrato histórico.
- Los cinco cambios incompatibles intencionados de la migración 1.0.0→2.0.0 siguen documentados y comprobados. La revisión DEV2 añadió una sexta diferencia detectada por `oasdiff`: corregir la respuesta 401 de UserInfo para reflejar el runtime sin cuerpo y con `WWW-Authenticate`; no cambia el runtime y `openapi.v1.yaml` permanece intacto.
- D-019 sigue abierta.

## Correcciones de revisión aplicadas en `9096075`

- `email` y `email_verified` solo se emiten con el scope `email` concedido en
  access token, ID token, renovación y `/connect/userinfo`; sin el scope se
  omiten también en refresh. `/connect/userinfo` devuelve `email_verified` como
  booleano JSON. No se amplían scopes.
- `openapi.v2.yaml` retira `email` de `g3-web` y `g4-web`; `g2-web` conserva
  `openid profile deportiva.api` y D-019 sigue pendiente; `openapi.v1.yaml` no
  se modifica. `ClientRegistryContractTests` valida contrato, configuración de
  desarrollo/pruebas y registro OpenIddict de los cinco clientes intergrupales.
- `offline_access` se rechaza con `invalid_scope` en los clientes web
  intergrupales antes de la validación de permisos de grant de OpenIddict, sin
  habilitar refresh ni modificar scopes de clientes.
- Pruebas nuevas/actualizadas fallaban con `661c02d` y pasan con `9096075`;
  validación completa registrada en
  [`validacion-integracion-definitiva.md`](./validacion-integracion-definitiva.md).

## Revisión individual de tareas DEV4

| Tarea | Evidencia revisada | Conformidad | Estado |
| --- | --- | --- | --- |
| T088 | `PermissionPolicies.cs`, `AuthorizationTests` y matriz T083 | DEV4 conforme en políticas | Evidencia verde; cierre formal pendiente |
| T089 | `AuditService.cs`, `AuditTests` y eventos de logout/revocación | DEV4 conforme en auditoría | Evidencia verde; cierre formal pendiente |
| T090 | `AuthorizationTests`, `AuditTests` y prueba D-022 en `RefreshTokenFlowTests` | **DEV2 conforme sobre D-022/T090**; cierre formal de T090 pendiente de DEV4/equipo | **Abierta** |
| T083 | Matriz T083 34/34 y regresión definitiva | DEV2 solicitó publicar para revisar y ejecutar la regresión definitiva | **Abierta hasta aceptación formal** |
| T064 | Revisión final `code-review` del diff y hallazgos documentados | Técnicamente completada; hallazgo IMPORTANT corregido | Cierre formal pendiente de aprobación de PR #41 |
| T065 | Quickstart limpio, SC-001 42 s y trazabilidad SC-001 a SC-018 | Técnicamente completada | Cierre formal pendiente de aprobación de PR #41 |
| T093 | Runtime publica OpenAPI 2.0.0; v1 histórico preservado; Redocly/oasdiff/seguridad/CC local y PR #41 abierta | Técnicamente completada | Cierre formal pendiente de CI remota final y aprobación/merge |

## Decisiones ya resueltas

- **Renovación de la cookie**: conforme DEV3; sin `ShouldRenew` por petición, `SlidingExpiration = false` y autoridad del servidor sobre inactividad y absoluta.
- **Limpieza de cookie en logout/revocación**: solo se limpia si la sesión de la cookie ya no está activa.
- **`browser_id`**: conforme DEV3; claim firmado de comprobación, nunca clave de búsqueda.
- **Scopes `g2-web`**: decisión DEV2 2026-12-20; contrato/spec alineados.
- **`cookieAuth` OpenAPI**: decisión DEV2 2026-12-20; `cookieAuth` = cookie dedicada, SSO separada.
- **Claims de correo**: `email` y `email_verified` dependen del scope `email`
  concedido; `/connect/userinfo` usa booleano JSON para `email_verified`.
- **`offline_access` en clientes web intergrupales**: rechazo `invalid_scope`
  antes de permisos de grant, sin ampliar scopes ni habilitar refresh.
- **D-022 / T090**: conformidad de DEV2 registrada el 2026-12-20; T090 continúa
  abierta hasta su cierre formal con DEV4/equipo.

## Reglas

- No se declara conformidad no comunicada expresamente.
- La matriz reproducible no sustituye la suite del repositorio; los recuentos se reportan por separado.
- No se publica ni se fusiona ningún PR en esta fase sin autorización.
