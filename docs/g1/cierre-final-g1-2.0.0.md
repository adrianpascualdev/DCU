# Cierre final G1 Identity 2.0.0 — evidencia de validación

- **Fecha**: 2026-12-21
- **Rama**: `dev1/cierre-final-g1-2.0.0`, creada desde la común
  `001-g1-identidad-contrato-mock` en `b0f663ecee1100baa4a022a135521078cec5f6dc`
  (PR #42 fusionada).
- **`main`**: intacta en `dac8e40c32b6fc911cd527c85f20b06ba0ccf63f`; no se ha
  modificado ni fusionado nada allí.
- **SDK/runtime**: .NET SDK `10.0.405`, runtime `10.0.16`, Node `v23.11.1`, npm `10.9.2`.
- **Regla**: se cierran tareas con evidencia ejecutada y verificable; no se
  atribuyen aprobaciones externas no recibidas. T056 permanece abierta por la
  condición de ejecución programada en `main`.

## 1. Cambios realizados en la revisión final

- **T052 — cobertura de las 23 operaciones de `openapi.v2.yaml`**:
  - `ContractResponseAssertions` valida opcionalmente las cabeceras
    documentadas (`Location`, `Cache-Control`, `WWW-Authenticate`, `ETag`,
    `Retry-After`), los cuerpos JSON/no JSON y el cuerpo vacío de respuestas
    sin `content`.
  - `OpenIddictConfigurationTests` induce un fallo controlado de discovery y
    JWKS y valida el `500 application/problem+json`; conserva el `200` real.
  - `PkceFlowTests`, `TokenValidationTests`, `RefreshTokenFlowTests` y
    `LogoutFlowTests` contrastan éxito y error de las operaciones OIDC con el
    esquema y cabeceras de v2.
  - `openapi.v2.yaml` documenta de forma aditiva el `200 text/html` del
    formulario de confirmación de `GET /connect/logout`; `openapi.v1.yaml`
    histórico no cambia y `MIGRATION-v2.md` refleja la precisión.
- **Correcciones concretas de runtime detectadas**:
  - `OidcEndpoints` añade `Cache-Control: no-store` en autorización, token,
    userinfo y confirmación de logout, conforme al contrato.
  - `OAuthAuthorizationErrorMiddleware` normaliza a JSON `OAuthError` los
    errores `400` de texto plano que OpenIddict devolvía en `/connect/*`.
  - `OpenIddictConfiguration` activa `EnableTokenEntryValidation()` para que
    un access token revocado deje de ser aceptado en `/me` (US3 escenario 2).
- **T034**: se crea `InvalidTokenTests.cs` con los seis casos exigidos:
  caducado, revocado, firma inválida, `alg=none`, emisor incorrecto y
  audiencia incorrecta; todos se contrastan en `/me` contra `401
  identity.session.invalid`.
- **T033**: `AuthorizationTests` incluye además la comprobación estable de
  `identity.user.not_found` y `identity.request.invalid`.
- **Documentación**: se actualizan matriz del contrato, guía de consumo,
  CHANGELOG con revisión DEV1, quickstart, estado de T056 y evidencias de
  validación. La UI no requirió cambios de código; su README se alinea con el
  host integrado y los clientes `g2-web`/`g3-web`/`g4-web`.

## 2. Resultados de la regresión final (ejecutados)

| Comprobación | Resultado real |
| --- | --- |
| Build Release `G1.Identity.slnx` | **Correcto: 0 avisos / 0 errores** |
| UI `npm ci && npm run typecheck && npm run build` | **Correcto** (React 19, TypeScript estricto, Vite) |
| `G1.Identity.ContractTests` | **480 total, 479 correctas, 1 omitida (T061 sin `G1_ME_ORIGIN`), 0 fallidas** |
| `G1.Identity.CompatibilityTests` | **8/8** |
| E2E Chromium (`G1_RUN_SELECTOR_E2E=1`, `G1_RUN_SELECTOR_ERROR_A11Y=1`) | **28 total, 22 correctas, 6 omitidas OAuth, 0 fallidas** |
| E2E Firefox (mismas variables) | **28 total, 22 correctas, 6 omitidas OAuth, 0 fallidas** |
| OAuth `AuthorizationFlowSpecs` Chromium | **6/6 correctas, 0 fallidas, 0 omitidas** |
| OAuth `AuthorizationFlowSpecs` Firefox | **6/6 correctas, 0 fallidas, 0 omitidas** |
| T061 `PerformanceTests` con host real y Bearer emitido por PKCE | **1/1**, p95 **3.652 ms** (`n=100`, calentamiento 5) |
| Quickstart controlado §§5, 7, 8, 9 y 17 | **OK**: `/me` 200/401, sesiones/logout/revocación, catálogos 10 roles/3 permisos con ETag/304, 15 personas/reset 204, verificación/delegación/contactos y lote 101 → 400 |
| Redocly `2.83.0` v2 / v1 | Válidos; **0 errores**; 6 / 5 avisos existentes |
| `check-openapi-2.0.sh` con oasdiff `1.43.0` | **6/6 diferencias conocidas**, ninguna inesperada |
| `check-openapi-breaking.sh` | Sin cambios incompatibles frente a la común |
| `export-openapi.sh all` | **OK**; v2/copia/publicado equivalentes; ETag `"A8CC9F26A59FD9DE3226B9146D6D40D40B549AA97AFF17607DF47FFE8ED94444"`; v1 histórico válido |
| Auditoría NuGet | **Sin paquetes vulnerables** |
| Escaneo de secretos (`git grep`) | **Sin hallazgos** |
| `git diff --check` | **OK** |

## 3. Evidencias por tarea y cierre

### DEV1

- **T056 — abierta / bloqueada**: pasos de CI presentes y CI de push/PR verde
  (incluido el run `50761033359` posterior a PR #42 en `b0f663e`), pero no
  existe un run `event=schedule` en `main` que incluya esta integración.
  `main` permanece en `dac8e40`; no se modifica ni se declara superada una
  ejecución programada inexistente. Evidencia actualizada en
  [`evidencias/t056-ci-programada.md`](./evidencias/t056-ci-programada.md).

### DEV3

- **T036 / T037**: `/me`, `/summary` y `/lookup` implementados y cubiertos por
  `IdentityEndpointsTests`, `ContactIsolationTests` y validación rápida
  controlada; `Cache-Control: no-store`, correlación, minimización y límites
  verificados.
- **T051**: quickstart §9 ejecutado en entorno controlado: 15 personas
  ficticias, sin claves `token.*` como personas, `fixtureVersion`, reset 204
  idempotente.
- **T071**: `ContactIsolationTests` y `TokenValidationTests` cubren UserInfo
  propio, ausencia de contacto ajeno y el endpoint consentido 2.0.0.
- **T084 / T085 / T086 / T087**: `UserPermissionAssignment`, semillas
  explícitas, fixtures con `verificationStatus`/`channels`/`delegations`, los
  tres endpoints intergrupales y sus pruebas quedan verdes; quickstart §17
  contrasta verificación, delegación, contactos y límite 101.

### DEV4

- **T018 / T033 / T035 / T038 / T040 / T041 / T042 / T044 / T045 / T068 / T069**:
  implementación y suites `ErrorMappingTests`, `AuthorizationTests`,
  `CatalogTests`, `SessionTests`, `SessionEndpointTests`, `AuditTests` y
  `IdentityEndpointsTests` verdes en la regresión completa.
- **T034**: `InvalidTokenTests` 6/6; se corrigió la validación de entradas de
  token revocadas en `/me`.
- **T039 / T046**: quickstart §§5, 7 y 8 ejecutado en entorno controlado;
  `401/403/404/400/200`, TTL/caducidad y revocación/refresh contrastados por
  separado en `EdgeCaseTokenTests`, `RefreshTokenFlowTests` y
  `LogoutFlowTests`.
- **T052**: matriz 23/23 en
  [`tests/G1.Identity.ContractTests/README.md`](../../tests/G1.Identity.ContractTests/README.md);
  T052 cerrada.
- **T060**: revisión `code-review` de `BuilderExtensions`/`AppExtensions`,
  cabeceras, CORS, antiforgery, rate limiting, CSP y logs. Hallazgos
  concretos corregidos (cabeceras `no-store` OIDC y normalización JSON de
  errores OAuth); sin hallazgos CRITICAL/IMPORTANT abiertos en el alcance.
- **T066**: `SecurityHeadersAndSecretScanTests` y `PipelineIntegrationTests`
  verdes; escaneo de secretos limpio.

### DEV5

- **T004 / T029**: `package.json`, `package-lock.json`, `tsconfig.json`,
  `vite.config.ts`, selector React/TypeScript y CSS pasan typecheck/build y
  E2E; sin almacenamiento de tokens.
- **T053**: `AuthorizationFlowSpecs` **6/6 en Chromium y 6/6 en Firefox** en
  entorno controlado con host y callback HTTPS; CI de push/PR ejecuta Chromium.
- **T054**: `AccessibilitySpecs` **7/7 por navegador** con axe/contraste,
  teclado y foco; evidencia manual NVDA consolidada en
  [`evidencias/t054-nvda.md`](./evidencias/t054-nvda.md).
- **T057**: §§10–11 del quickstart ejecutados y registrados en
  [`validacion-fase-a.md`](./validacion-fase-a.md#11-cierre-final-g1-20-2026-12-21).
- **T058**: guía revisada y contrastada por DEV1 contra contrato, migración,
  PKCE, D-003/D-016/D-017, permisos, logout y revocación.
- **T061**: `PerformanceTests` 1/1 con p95 **3.652 ms**, excluyendo
  calentamiento y con 100 muestras.
- **T062**: revisión de idioma: textos funcionales y `.resx` en castellano,
  identificadores en inglés, sin textos de relleno; `SelectorMessageSpecs`
  verde en ambos navegadores.
- **T063**: `CHANGELOG-contrato.md` revisado por DEV1 el 2026-12-21,
  incluyendo la precisión aditiva del logout GET.
- **T070 / T072 / T091**: `TokenStorageSpecs`, `ProviderSubstitutionTests`,
  `ModuleClientSelectorSpecs` (3/3 por navegador) y guía/configuración de
  `g2-web`/`g3-web`/`g4-web` verdes; sin secretos ni refresh en navegador.
- **T092**: aceptación US6/US7 documentada en
  [`validacion-dev5.md`](./validacion-dev5.md#cierre-final-dev5--validación-sobre-la-común-y-cierre-t092-2026-12-21)
  con las suites y límites externos explícitos.

## 4. Recuento final

- **92/93 tareas cerradas** en `tasks.md`.
- **Única tarea abierta: T056**, bloqueada por la ausencia de una ejecución
  programada en `main` que incluya esta integración; no afecta al resto de
  cierres ni autoriza a modificar `main`.
