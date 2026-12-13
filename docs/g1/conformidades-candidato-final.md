# Conformidades del candidato final — registro

- **Fecha**: 2026-12-13
- **Candidato (checkpoint)**: `dev1/integracion-g1-2.0.0-final@3ba9b13`
- **Código validado**: `4ed511b7cb9a2986274445b36312a0269fcaa976`
- **Rama de evidencia**: `dev1/integracion-g1-2.0.0-final-evidence`
- **Estado global**: **candidato técnico; no publicable hasta las conformidades DEV2/DEV4/DEV5**.

## Registro

| Elemento | Responsable | Conformidad | Evidencia / solicitud |
| --- | --- | --- | --- |
| Candidato `3ba9b13` / código `4ed511b` | DEV1 | **CONFORME** (2026-12-13) | Build Release 0/0; ContractTests 410/409/1/0; Compatibility 8/8; E2E Chromium/Firefox 22/6/0 |
| `AddIdentityHostAuthentication()` en `TokenValidationTests`/`SelectorHostFixture` | DEV2 | **PENDIENTE** | 19/19 refresh; 6/6 G1.Smart; 22/6/0 E2E |
| `RestoreLogoutConfirmationRequestHandler.cs` (antiforgery) | DEV2 | **PENDIENTE** | [`solicitud-revision-dev2-logout.md`](./solicitud-revision-dev2-logout.md); 19/19 logout; 410/409/1 |
| `/me` cookie-only sin `sid` | DEV2 (con DEV3) | **PENDIENTE** | [`analisis-me-cookie-sid.md`](./analisis-me-cookie-sid.md); reproducido 401 `identity.session.invalid` |
| T083 33/33 contractual | DEV2 / DEV4 / DEV5 | **PENDIENTE de aceptación** | [`evidencias/t083-33-33.txt`](./evidencias/t083-33-33.txt); [`scripts/validate-t083.sh`](../../scripts/validate-t083.sh) |
| D-022 / T090 | DEV2 | **PENDIENTE de aceptación formal** | Prueba D-022 1/1; T090 abierta |
| T088 / T089 | DEV4 | **PENDIENTE de cierre formal** | `AuthorizationTests` + `AuditTests` 32/32; `AuditTests` 2/2 |
| T093 | DEV1 | **BLOQUEADA** | Depende de T083, T090 y de las conformidades anteriores |

## Reglas

- Una celda `PENDIENTE` no equivale a conformidad ni a cierre.
- No se modifica `tasks.md` en este trabajo.
- No se publica ni se abre PR hasta que DEV2/DEV4/DEV5 completen sus revisiones.
- La validación externa 33/33 y la matriz reproducible 33/33 coinciden en resultado; no sustituyen la suite del repositorio (`AuthorizationTests` + `AuditTests` 32/32; `G1.Identity.ContractTests` 410/409/1).
