# Conformidades y decisiones — G1 Identity 2.0.0

- **Fecha**: 2026-12-20
- **Candidato de referencia**: `0c65e54` (`dev1/integracion-g1-2.0.0-final-evidence`)
- **Rama local de integración**: `dev1/integracion-g1-2.0.0-definitiva`
- **Base común verificada**: `42cf501` (`origin/001-g1-identidad-contrato-mock`)
- **Corrección de logout OIDC integrada**: `47d3244` (merge `fc53be6`)
- **Correcciones de revisión**: `9096075ce5f7ae7a7a4957141cb9259c072bbd6f`
- **Publicación técnica OpenAPI 2.0.0 / cierre DEV1**: `71173d4dc0e03c042bd37f1ae8f2a76cc73eb4d3`; PR #41 fusionada en `cdd7250c61674171e673997872b2609ec02ac40a` (2026-12-20T22:33:08Z) sobre `001-g1-identidad-contrato-mock`, con CI remota verde.
- **Estado global**: PR #41 integrada en la rama común; `main` sin modificaciones. DEV4 aprobó formalmente `440c70c` y cerró T088/T089/T090/D-022 conjuntamente con la conformidad de DEV2 sobre D-022/T090 ya registrada. T083 queda cerrada por aceptación formal expresa de DEV2 sobre el HEAD `440c70c` con evidencia de 34/34 comprobaciones correctas. T093/T064/T065 quedan cerradas tras fusión y CI remota verde. **Actualización final 2026-12-21**: T052 queda cerrada con matriz 23/23 y evidencia en [`cierre-final-g1-2.0.0.md`](./cierre-final-g1-2.0.0.md); el resto de tareas abiertas se cerraron con evidencia objetiva salvo **T056**, que permanece abierta por no existir ejecución programada en `main` (92/93 cerradas).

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
| Revisión formal DEV4 sobre `440c70c` | DEV4 | **APPROVED**: cierre formal de T088 y T089, y de T090/D-022 conjuntamente con DEV2; T052 permanece abierta | 2026-12-20 |
| Aceptación formal de T083 | DEV2 | **Conforme**: aceptación expresa sobre el HEAD `440c70c` con evidencia de **34/34** comprobaciones correctas; cierre formal de T083 | 2026-12-20 |
| Fusión y CI de PR #41 | DEV1 / equipo | **Fusionada** en `001-g1-identidad-contrato-mock` (`cdd7250`); CI remota verde; T093/T064/T065 cerradas | 2026-12-20 |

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
| T088 | `PermissionPolicies.cs`, `AuthorizationTests` y matriz T083 | DEV4 conforme en políticas y cierre formal expreso sobre `440c70c` | **Cerrada** |
| T089 | `AuditService.cs`, `AuditTests` y eventos de logout/revocación | DEV4 conforme en auditoría y cierre formal expreso sobre `440c70c` | **Cerrada** |
| T090 | `AuthorizationTests`, `AuditTests` y prueba D-022 en `RefreshTokenFlowTests` | **DEV4 cierre formal sobre `440c70c`** conjuntamente con la conformidad de DEV2 sobre D-022/T090 registrada | **Cerrada** |
| T083 | Matriz T083 34/34 y regresión definitiva | DEV2 aceptación formal expresa sobre el HEAD `440c70c` con 34/34 comprobaciones correctas | **Cerrada** |
| T064 | Revisión final `code-review` del diff y hallazgos documentados | Hallazgo IMPORTANT corregido; PR #41 fusionada con CI verde | **Cerrada** |
| T065 | Quickstart limpio, SC-001 42 s y trazabilidad SC-001 a SC-018 | Evidencia completa; PR #41 fusionada con CI verde | **Cerrada** |
| T093 | Runtime publica OpenAPI 2.0.0; v1 histórico preservado; Redocly/oasdiff/seguridad y CI remota verde tras fusión | Evidencia completa; PR #41 fusionada en `cdd7250` | **Cerrada** |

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
- **D-022 / T090**: conformidad de DEV2 registrada el 2026-12-20 y cierre
  formal de DEV4 sobre `440c70c`; T090 cerrada tras la fusión de PR #41.

## Reglas

- No se declara conformidad no comunicada expresamente.
- La matriz reproducible no sustituye la suite del repositorio; los recuentos se reportan por separado.
- No se publica ni se fusiona ningún PR en esta fase sin autorización.
