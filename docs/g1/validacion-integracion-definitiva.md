# Validación de la integración definitiva G1 Identity 2.0.0

- **Fecha**: 2026-12-20
- **Rama**: `dev1/integracion-g1-2.0.0-definitiva`
- **Base común verificada**: `42cf501aca50b5796cf21f0450e0fd9f2fbeb0de`
  (`origin/001-g1-identidad-contrato-mock`)
- **Candidato de referencia**: `0c65e5461c5385018dae886cf519985fb7f54e96`
- **PR17 / DEV2**: `0ea1569859b7e5eee3ec28b2d69af304bf558c01`
- **PR30 / DEV5**: `a1fce8732f28eba6d706493b1462fa35133809ad`
- **DEV4**: `9ae72a64a847299accee24e9fa64cc416f149578`
- **DEV3**: `5d0d4861e065cbb859949f32318ab93e54c9441e`
- **Corrección logout OIDC**: `47d32447cddcbb0a797d0fe5e0291e3b4085cddf` (merge `fc53be67`)
- **Commit de código de la integración final**: `a1fb7719c9c9db933cacc61041ffbc060f166fc9`
- **Commit de correcciones de revisión**: `9096075ce5f7ae7a7a4957141cb9259c072bbd6f`
- **SDK**: `10.0.405` · **runtime**: `10.0.16`
- **Estado**: integración local validada tras atender las observaciones de DEV2/DEV5. No fusionada.

> **Vigencia**: este informe conserva los recuentos y la comparación oasdiff del candidato indicado en sus commits (hasta `9096075`). La validación posterior de UserInfo, T052 y el alcance OpenAPI 2.0.0 de 23 operaciones está en [`validacion-dev2-t052-userinfo.md`](./validacion-dev2-t052-userinfo.md); no se reescriben aquí los resultados históricos.

## 1. Integración y cambios de la fase final

- Rama creada sobre la común verificada `42cf501`; incluye el candidato
  `0c65e54`, PR17/DEV2 (`0ea1569`), PR30/DEV5 actualizado (`a1fce87`) y
  DEV3/DEV4 ya presentes en la común.
- Merge local de la corrección `47d3244`: `fc53be6`. La rama original
  `dev1/fix-logout-cookie-dedicada` se conserva como referencia.
- **g2-web**: contrato 2.0.0, especificación, guía y pruebas alineados con la
  decisión DEV2 del 2026-12-20: `openid profile deportiva.api`, sin `email` ni
  `identity.api` mientras D-019 siga pendiente. Runtime y configuración ya lo
  excluían; se añadieron pruebas de contrato y rechazo runtime.
- **OpenAPI 2.0.0**: `cookieAuth` representa `__Host-g1.api-session`; la cookie
  SSO `__Host-g1.session` se documenta separada como `ssoCookie`; servicios y
  `getCurrentIdentity` actualizados. `openapi.v1.yaml` se conserva sin cambios
  como contrato histórico.
- **oasdiff**: se documenta el nuevo cambio incompatible intencionado
  `api-security-component-api-key-name-changed`; `check-openapi-2.0.sh` exige
  ahora los **5 cambios conocidos** (4 errores y 1 aviso) y sigue fallando ante
  cambios inesperados o ausentes.
- **T054**: consolidada la evidencia aportada por DEV5 en
  [`evidencias/t054-nvda.md`](./evidencias/t054-nvda.md), con automatización
  7/7 por navegador, revisión manual NVDA y límites documentados.
- **T083 harness**: ante un `429` reinicia el flujo completo con un nuevo
  `request_uri` en lugar de reutilizar uno consumido; no modifica el rate limit
  del servidor. En la ejecución final el host devolvió `429` dos veces y la
  matriz terminó 34/34 sin reutilizar `request_uri`.

### 1.1 Correcciones de revisión sobre `661c02d` (`9096075`)

- **Emisión por scopes**: `email` y `email_verified` solo se emiten en access
  token, ID token, renovación y `/connect/userinfo` cuando se concede el scope
  `email`; sin ese scope se retiran también al renovar y no se conceden scopes
  nuevos. `/connect/userinfo` devuelve `email_verified` como booleano JSON, no
  como cadena. Pruebas de regresión en `ClaimsTransformationTests`,
  `TokenValidationTests`, `IntegrationAuthorizationTests` y
  `RefreshTokenFlowTests`; las nuevas pruebas fallaban antes de la corrección.
- **Contrato y registro de clientes**: `g3-web` y `g4-web` ya no declaran
  `email` en `openapi.v2.yaml`; `g2-web` conserva `openid profile deportiva.api`
  y D-019 sigue abierta; `openapi.v1.yaml` permanece intacto.
  `ClientRegistryContractTests` alinea los cinco clientes intergrupales entre
  contrato, `appsettings.Development.json`, `integrationclients.testing.json` y
  registro OpenIddict, con scopes aprobados explícitos y conjuntos de clientes
  exactos.
- **`offline_access`**: el handler de integración se ejecuta antes de
  `ValidateGrantTypePermissions` y responde `invalid_scope` a `offline_access`
  (o a scopes de API no autorizados y ausentes) para `g2-web`, `g3-web` y
  `g4-web`, sin ampliar permisos ni habilitar refresh. El runtime devolvía antes
  `invalid_request`; el contrato y las pruebas quedan alineados con el
  `invalid_scope` documentado.
- **Documentación contractual**: `MIGRATION-v2.md`, `README.md` de contratos y
  `quickstart.md` aclaran la emisión condicionada por scope y el booleano de
  userinfo; el comentario de CI y `check-openapi-2.0.sh` conservan el control
  estricto de los 5 cambios incompatibles intencionados.

## 2. Resultados reales de la validación definitiva

| Comprobación | Resultado |
| --- | --- |
| Build Release | **0 avisos / 0 errores** |
| `G1.Identity.ContractTests` completa | **467 total, 466 correctos, 1 omitido (T061), 0 fallos** |
| `G1.Identity.CompatibilityTests` | **8/8** |
| `ClaimsTransformationTests` + `IntegrationAuthorizationTests` + `ClientRegistryContractTests` | **29/29** |
| `TokenValidationTests` + `RefreshTokenFlowTests` | **21/21** |
| `LogoutFlowTests` | **21/21** |
| `DedicatedSessionCookieTests` | **24/24** |
| `SessionEndpointTests` | **7/7** |
| `SessionTests` | **11/11** |
| `RefreshTokenFlowTests` | **18/18** |
| `OpenApiDocumentTests` + `SwaggerAvailabilityTests` | **15/15** |
| `SmartAuthenticationTests` | **6/6** |
| `AuthorizationTests` + `AuditTests` | **32/32** |
| D-022 (`PermissionRevocationKeepsIssuedJwtAndSessionButNewEmissionAndMeExcludePermission`) | **1/1** |
| E2E Chromium (`G1_RUN_SELECTOR_ERROR_A11Y=1`) | **28 total, 22 correctos, 6 omitidos (AuthorizationFlowSpecs), 0 fallos** |
| E2E Firefox (`G1_RUN_SELECTOR_ERROR_A11Y=1`) | **28 total, 22 correctos, 6 omitidos (AuthorizationFlowSpecs), 0 fallos** |
| `AuthorizationFlowSpecs` | **6/6** ejecutadas aparte contra host real y callback HTTPS local |
| T061 `PerformanceTests` | **1/1** ejecutada aparte con `G1_ME_ORIGIN` y Bearer real (p95 **1.650 ms**) |
| Matriz T083 | **34/34** ([evidencia](./evidencias/t083-34-34.txt)) |
| Redocly v1 | Válido; 5 avisos preexistentes |
| Redocly v2 | Válido; 5 avisos preexistentes + 1 aviso `no-unused-components` por `ssoCookie` documentado separadamente |
| `check-openapi-2.0.sh` con oasdiff 1.43.0 | **5/5 cambios conocidos** |
| `export-openapi.sh all` | Contrato v1, copia incrustada y runtime equivalentes |
| `check-openapi-breaking.sh` | Sin cambios incompatibles frente a la común |
| Auditoría NuGet | **Sin paquetes vulnerables** |
| Escaneo de secretos | **Sin hallazgos** |
| `git diff --check` | OK |

Las 6 pruebas omitidas de E2E y T061 se ejecutaron por separado; no se
contabilizan como superadas por omisión.

## 3. Conformidades y pendientes

- **DEV1**: integración local validada, evidencia T083 34/34, T054 consolidada
  y contrato 2.0.0/especificación alineados.
- **DEV2**: conformidades expresas en logout/antiforgery `4ed511b`, diseño de
  cookie dedicada, fixture refresh `66a3c35`, scopes `g2-web`, `cookieAuth` y
  semántica D-022; revisión técnica conforme sobre `661c02d` en la corrección
  `47d3244`, cookie dedicada, sesiones/refresh/revocación, T083 34/34 y
  semántica D-022, sin declarar APPROVE definitivo. **Pendiente**: revisión de
  las correcciones `9096075` y cierre conjunto de D-022 con DEV4.
- **DEV3**: conformidad técnica en `browser_id` y renovación de sesión.
- **DEV4**: conformidad técnica en políticas y auditoría.
- **DEV5**: conformidad técnica e integración de `a1fce87`/`f790b19`, con
  revisión técnica conforme sobre `661c02d`, T054 consolidada y validación
  frontend/compatibilidad/OAuth; no equivale a APPROVE definitivo. **Pendiente**:
  revisión de las correcciones `9096075`.
- **T090/D-022**: prueba técnica 1/1 y suite 447/446/1; falta cierre formal
  conjunto DEV2/DEV4. T090 sigue abierta.
- **T083/T093**: T083 con matriz 34/34 y evidencia; T093 técnicamente completada
  en `71173d4` (runtime publica OpenAPI 2.0.0, v1 histórico preservado y pruebas
  HTTP de correspondencia), con cierre formal pendiente de CI remota, revisión
  y aprobación de la PR.
- **T064/T065**: técnicamente completadas el 2026-12-20 (revisión `code-review`
  y quickstart limpio con SC-001 en 42 s); evidencia en
  [`cierre-dev1-t093-t064-t065.md`](./cierre-dev1-t093-t064-t065.md). T056
  permanece abierta: las 13 ejecuciones programadas de `main` son sobre
  `main@dac8e40` y no acreditan la ejecución programada de esta rama.

La PR definitiva contra `001-g1-identidad-contrato-mock` queda preparada para
revisión de DEV2, DEV3, DEV4 y DEV5; no se fusiona hasta recibir la conformidad
definitiva de DEV2 y las aprobaciones necesarias.
