# Cierre técnico DEV1 — T093, T064, T065 y estado de T056

- **Fecha**: 2026-12-20
- **Rama**: `dev1/integracion-g1-2.0.0-definitiva`
- **Commit de código validado**: `71173d4dc0e03c042bd37f1ae8f2a76cc73eb4d3`
- **PR**: #41, abierta contra `001-g1-identidad-contrato-mock`, sin fusionar
- **Regla**: se distingue la finalización técnica de DEV1 del cierre formal de tareas o decisiones que dependan de revisión, aceptación o merge. No se modifica `main`.

## T093 — Publicación efectiva de OpenAPI 2.0.0 en runtime

### Cambios realizados

- `openapi.v2.yaml` declara `x-runtime-status.implemented-version: 2.0.0`; se añadieron los
  `x-success-example` que faltaban en respuestas de éxito sin cuerpo o redirección y se mantiene
  `openapi.v1.yaml` sin cambios como histórico 1.0.0.
- `src/G1.Identity.Mock/OpenApi/ContractDocument.json` se regeneró desde `openapi.v2.yaml`.
- `DocsEndpoints`, `ContractDocumentProvider`, `ContractDocumentInvariants` y
  `OpenApiDocumentWriter` validan el documento 2.0.0, sus etiquetas, sus 22 operaciones y
  `info.version` antes de publicarlo; Swagger UI usa el título y el contrato 2.0.0.
- `scripts/export-openapi.sh` trabaja con el contrato vigente 2.0.0, valida el histórico 1.0.0
  (18 rutas, 19 operaciones, 23 esquemas y 5 etiquetas), comprueba copia incrustada, documento
  servido, Swagger, ETag/304 y CSP, y construye siempre el host Release antes de la comprobación.
- Pruebas nuevas/actualizadas:
  - `OpenApiDocumentTests`: contrato v2 vigente y v1 histórico, seguridad, ejemplos y respuestas vacías.
  - `SwaggerAvailabilityTests`: metadatos HTTP servidos, comparación semántica documento servido ↔
    `openapi.v2.yaml` (rutas, métodos, `operationId`, etiquetas, esquemas, seguridad y clientes),
    alcance HTTP de las 22 operaciones documentadas, ETag/304 y ausencia en Production.
  - `ContractResponseAssertions` valida las respuestas HTTP actuales contra `openapi.v2.yaml`.

### Evidencias ejecutadas

| Comprobación | Resultado |
| --- | --- |
| `OpenApiDocumentTests` + `SwaggerAvailabilityTests` | **15/15**, 0 fallos |
| `scripts/export-openapi.sh all` | **OK**, código 0; contrato 2.0.0, copia incrustada, documento publicado y v1 histórico equivalentes/válidos |
| ETag del documento publicado | `"2B892F5CECDF7B6C772C92C22EDC89C281CA0E70CE583D6865D2C8DA34C6ECCF"` |
| `GET /openapi/v1.json` | `200`, OpenAPI `3.1.0`, `info.version=2.0.0`, 21 rutas, 22 operaciones, 6 etiquetas, 30 esquemas, `cookieAuth=__Host-g1.api-session` |
| Operaciones documentadas enrutadas | **22/22** responden algo distinto de `404`/`405` por HTTP en el host real |
| Redocly `2.83.0` v2 / v1 | Válidos; 6 y 5 avisos preexistentes/documentados, 0 errores |
| `check-openapi-2.0.sh` con oasdiff `1.43.0` | **5/5** cambios incompatibles intencionados |
| `G1.Identity.ContractTests` completa | **467 total, 466 correctos, 1 omitido (T061), 0 fallos** |
| `G1.Identity.CompatibilityTests` | **8/8** |
| `openapi.v1.yaml` histórico | Sin cambios; prueba específica de preservación en verde |

La publicación técnica no declara por sí sola la conformidad formal de tareas o decisiones.

## T064 — Revisión final del diff con `code-review`

Se aplicó la skill `code-review` (`.github/skills/code-review/SKILL.md` y
`references/review-guidelines.md`) sobre el diff de la integración y los cambios de T093/T065.

- **IMPORTANT corregido**: `scripts/export-openapi.sh` reutilizaba el DLL Release si ya existía y
  podía validar una compilación obsoleta. Ahora reconstruye siempre el host Release antes de
  arrancar la comprobación runtime; `scripts/export-openapi.sh all` se repitió con resultado OK.
- **CRITICAL / IMPORTANT abiertos**: ninguno.
- **Riesgos residuales documentados (no bloquean T064)**:
  - los verbos POST de `/connect/authorize` y `/connect/userinfo` existen en el host, pero el
    contrato histórico y el vigente solo documentan GET; es una laguna preexistente de cobertura
    contractual (T052) y no una regresión introducida por esta revisión;
  - la aceptación formal de T083/T090, D-022/D-019 y las aprobaciones de PR #41 siguen fuera del
    alcance de una revisión de código local;
  - la ejecución programada de esta rama en `main` no se ha producido y no se acredita.

No se añadieron cambios de comportamiento de aplicación como resultado de la revisión; el único
ajuste fue el script de verificación anteriormente indicado.

## T065 — Quickstart completo desde entorno limpio

- **Entorno**: clon limpio sin `bin`, `obj` ni `node_modules` en
  `/tmp/opencode/g1-quickstart-clean`, rama `dev1/integracion-g1-2.0.0-definitiva`, commit
  `71173d4dc0e03c042bd37f1ae8f2a76cc73eb4d3`; SDK `10.0.405`, runtime `10.0.16`.
- **SC-001 cronometrado**: inicio `2026-12-20T16:27:19Z` al completar el clon; primer `GET
  /api/v1/identity/me` con `200` a `2026-12-20T16:28:01Z`: **42 segundos**, muy por debajo de
  15 minutos. Incluyó restore, build .NET, `npm ci`/build de la UI, arranque del host, Swagger,
  flujo Authorization Code + PKCE, canje y `/me`.

| Sección del quickstart | Resultado real |
| --- | --- |
| 2. Restore/build/UI/arranque | Restore y build correctos (0 avisos/0 errores en el build Release posterior); UI compilada; host `https://localhost:7180` |
| 3. Swagger/OpenAPI | Swagger UI sirve `/openapi/v1.json`; `200`, OpenAPI `3.1.0`, `info.version=2.0.0`, 21 rutas y 6 etiquetas |
| 4. Authorization Code + PKCE | Selector `200`, POST nativo `303`, reanudación `302`, callback con `state` correcto, canje `200` con PKCE S256 (`expires_in` 299/300) |
| 5. `/me` | `200` con identidad y sesión; `Cache-Control: no-store`; sin credencial `401 identity.session.required`; Bearer inválido `401 identity.session.invalid` |
| 6. Userinfo | `200`; `sub`, `name`, `email`, `email_verified`; `email_verified` es booleano JSON |
| 7. Sesiones/logout | Listado `200`; sesión ajena `404 identity.user.not_found`; revoke-all `204`; logout `204`; `/me` posterior `401 identity.session.invalid` |
| 8. Catálogos | `200`; 10 roles, 3 permisos, `provisional=true`, `catalogVersion=1.0.0-provisional` |
| 9. Personas/reset | `200` con 15 personas y `fixtureVersion`; reset `204` |
| 10. Suites | ContractTests **467/466/1**, Compatibility **8/8**, E2E Chromium **28/22/6/0** |
| 11. Contrato/CI | Redocly v2/v1 válidos; `export-openapi.sh all` OK; oasdiff 5/5 cambios conocidos |
| 15–17. Contrato 2.0.0 y endpoints intergrupales | `verifyUser` `200 active`; `getDelegation` `200 active` con módulos; `lookupContacts` `200` con 1 ítem; lote de 101 `400 INVALID_REQUEST` |

### Correcciones de reproducibilidad encontradas y aplicadas

1. La sección 10 omitía `npm ci --prefix tests/G1.Identity.E2E`; el primer intento E2E limpio
   falló por falta de `node_modules/axe-core`. Se añadió el paso a `quickstart.md` y se repitió
   **28/22/6/0** correctamente.
2. Se documentó la alternativa sin PowerShell 7 usando el Node incluido por Playwright y se
   comprobó su instalación con código 0.
3. Se ajustó la expectativa de `expires_in` a 299/300 según la frontera del segundo.
4. `scripts/export-openapi.sh` reconstruye siempre Release para evitar validar un binario obsoleto.

La trazabilidad SC-001 a SC-018 actualizada está en
[`validacion-fase-a.md`](./validacion-fase-a.md#10-trazabilidad-sc-actualizada-2026-12-20).

## T056 — Estado comprobado de la ejecución programada en main

- Verificación por API de GitHub el 2026-12-20: rama por defecto `main`; workflow
  `CI G1 Identity` activo en `.github/workflows/ci-g1-identity.yml` en `main`; hay **13
  ejecuciones programadas** registradas sobre `main@dac8e40`, todas `completed success`; la
  última es la ejecución `50604343338` (evento `schedule`, `2026-12-20T08:54:10Z`), con los jobs
  de contrato y Firefox programado en `success`.
- La rama de integración/PR #41 no tiene una ejecución programada propia; sus ejecuciones de
  push/PR omiten `browser-scheduled` por diseño. No se ha modificado `main`, no se ha fusionado
  la PR y no se declara superada una ejecución programada de esta rama que no haya ocurrido.
- **Conclusión**: **T056 permanece abierta/bloqueada** para acreditar los cambios de la
  integración 2.0.0 mediante la ejecución programada en `main`; las ejecuciones programadas
  existentes corresponden a `main@dac8e40` y no cubren `71173d4`/PR #41.
