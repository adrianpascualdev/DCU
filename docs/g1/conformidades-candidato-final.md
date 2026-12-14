# Conformidades del candidato final — registro

- **Fecha**: 2026-12-14
- **Candidato base publicado (checkpoint)**: `dev1/integracion-g1-2.0.0-final-evidence@693551d`
- **Código heredado validado**: `4ed511b7cb9a2986274445b36312a0269fcaa976`
- **Commit de implementación**: `1bbfa75fa487b36f6d6115e08aff218fda71d4bb`
- **Rama de trabajo**: `dev1/integracion-g1-2.0.0-final-evidence`
- **Estado global**: **candidato técnico en revisión; T083 abierta hasta la regresión definitiva. D-022 sin aceptación formal.**

## Decisiones expresas de DEV2 (2026-12-14)

DEV2 revisó el candidato remoto `693551d` y comunicó:

1. **Conformidad expresa** con el fix de logout y antiforgery `4ed511b`.
2. **Conformidad** con el fixture de refresh `66a3c35`. Se conserva la versión integrada; no se duplica el parche de DEV2.
3. **Conformidad** con el diseño C para `/me`: cookie de sesión dedicada de G1, vinculada explícitamente a un `sid` e independiente de la cookie SSO.
4. **T083 sigue abierta** hasta la regresión definitiva.

Estas conformidades no incluyen D-022/T090 ni el cierre de T083/T088/T089/T093.

## Registro

| Elemento | Responsable | Conformidad | Evidencia / solicitud |
| --- | --- | --- | --- |
| Candidato `3ba9b13` / código `4ed511b` | DEV1 | **CONFORME** (2026-12-13) | Build Release 0/0; ContractTests; Compatibility 8/8; E2E Chromium/Firefox |
| `AddIdentityHostAuthentication()` en `TokenValidationTests`/`SelectorHostFixture` (`66a3c35`) | DEV2 | **CONFORME** (2026-12-14) | 19/19 refresh; 6/6 G1.Smart; 22/6/0 E2E. Se conserva la versión integrada. |
| `RestoreLogoutConfirmationRequestHandler.cs` (antiforgery, `4ed511b`) | DEV2 | **CONFORME** (2026-12-14) | [`solicitud-revision-dev2-logout.md`](./solicitud-revision-dev2-logout.md); 21/21 logout; 423/422/1 ContractTests |
| `/me` cookie-only: diseño C | DEV2 | **CONFORME al diseño** (2026-12-14) | Cookie dedicada `__Host-g1.api-session`; [`analisis-me-cookie-sid.md`](./analisis-me-cookie-sid.md) |
| Implementación del diseño C | DEV1 | **CONFORME técnico** (2026-12-14) | `DedicatedSessionCookieTests` 11/11; matriz T083 A35 |
| T083 34/34 contractual | DEV2 / DEV4 / DEV5 | **ABIERTA** hasta la regresión definitiva | [`evidencias/t083-34-34.txt`](./evidencias/t083-34-34.txt); [`scripts/validate-t083.sh`](../../scripts/validate-t083.sh) |
| D-022 / T090 | DEV2 | **PENDIENTE de aceptación formal** | Prueba D-022 1/1; T090 abierta |
| T088 / T089 | DEV4 | **PENDIENTE de cierre formal** | `AuthorizationTests` + `AuditTests` 32/32; `AuditTests` 2/2 |
| T093 | DEV1 | **BLOQUEADA** | Depende de T083, T090 y de las conformidades anteriores |

## Decisiones que aún requieren confirmación

| Decisión | Responsable | Propuesta DEV1 | Estado |
| --- | --- | --- | --- |
| Nombre público de la cookie dedicada `__Host-g1.api-session` y su reflejo documental/OpenAPI | DEV2 / DEV5 | Mantener el nombre interno y documentarlo; no cambiar `cookieAuth` del contrato en este paso | Pendiente de confirmación |
| Renovación deslizante de la cookie dedicada frente a la expiración por inactividad del servidor | DEV2 / DEV3 | El servidor es la autoridad: cada petición valida la sesión y la cookie se renueva mientras la sesión siga activa | Pendiente de confirmación |
| Revocación de la cookie dedicada al cerrar una sesión seleccionada en el logout SSO | DEV2 | Limpiar la cookie solo si apunta al `sid` revocado o si se cierra el último navegador | Pendiente de confirmación |
| Tratamiento de `browser_id` como vínculo adicional de la cookie dedicada | DEV2 / DEV3 | Guardar el vínculo en la sesión y compararlo con el claim firmado; nunca resolver sesiones por `browser_id` | Pendiente de confirmación |

## Reglas

- Una celda `PENDIENTE` no equivale a conformidad ni a cierre.
- No se modifica `tasks.md` en este trabajo.
- No se publica la PR definitiva hasta que DEV2/DEV4/DEV5 completen sus revisiones.
- La matriz reproducible 34/34 no sustituye la suite del repositorio.
