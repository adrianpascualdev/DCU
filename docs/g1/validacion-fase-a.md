# Validación de fase A — US1 (DEV1)

- **Fecha**: 2026-11-25
- **Rama**: `dev1/infra-contract`
- **Alcance**: T019–T024, secciones 2 y 3 de [`quickstart.md`](../../specs/001-g1-identidad-contrato-mock/quickstart.md)
- **Objetivo**: comprobar que el contrato OpenAPI 3.1 es navegable desde Swagger UI y verificable en CI, sin implementar US2 ni tareas de DEV2–DEV5.

## 1. Comandos ejecutados

```bash
dotnet restore G1.Identity.slnx
dotnet build G1.Identity.slnx --configuration Release --no-restore --no-incremental
dotnet test --solution G1.Identity.slnx --configuration Release --no-build

scripts/export-openapi.sh check
scripts/export-openapi.sh runtime
scripts/check-openapi-breaking.sh
```

Para la comprobación del contrato se usaron `@redocly/cli@2.83.0` y `oasdiff` mediante la imagen Docker `tufin/oasdiff:latest`, por no estar `oasdiff` instalado en el PATH local.

## 2. Resultados

| Comprobación | Resultado |
| --- | --- |
| Restauración | Correcta |
| Compilación Release | `0 Advertencia(s)`, `0 Error(es)` |
| Pruebas automatizadas | `41/41` correctas; 9 nuevas pruebas de US1 (4 de documento y 5 de Swagger/disponibilidad) |
| Contrato normativo | OpenAPI `3.1.0`, `info.version` `1.0.0`, 18 rutas, 19 operaciones, 23 esquemas, 5 etiquetas |
| Gobernanza | Presentes `x-reviewed-at` y `x-persistence-exception` (ADR-0002, alcance académico) |
| Seguridad | `cookieAuth` (`apiKey`/`cookie`, `__Host-g1.session`) y `bearerAuth` (`http`/`bearer`) |
| Ejemplos | Las 19 operaciones tienen ejemplo de éxito y de error; las respuestas vacías conservan `x-success-example` |
| Redocly | Válido con 5 advertencias preexistentes (localhost, `4XX` ausente en descubrimiento/JWKS y `2XX` ausente en la redirección 302 de autorización) |
| oasdiff | Sin cambios incompatibles frente a `origin/001-g1-identidad-contrato-mock` |
| Copia incrustada | `scripts/export-openapi.sh check` termina sin diff entre `openapi.v1.yaml` y `ContractDocument.json` |
| Documento publicado | `scripts/export-openapi.sh runtime` confirma equivalencia exacta con la copia incrustada |
| Caché del documento | `Cache-Control: no-cache`, ETag fuerte `"A00558FB50DE541C049C8A307F966E2DCA99D8BA642A3D2697FDDA7949C29ED4"` y `304` ante `If-None-Match` |
| Entornos | `/swagger` y `/openapi/v1.json` responden en Development/Testing y devuelven `404` en Production |
| Escaneo de secretos | Sin coincidencias con el patrón de claves, tokens de GitHub ni JWT de ejemplo |

## 3. Swagger UI real

Se arrancó el host en `Testing` sobre `http://127.0.0.1:5191` y se comprobó:

1. `/swagger` redirige a `/swagger/index.html` y devuelve HTML.
2. Se descargan correctamente `swagger-ui.css`, `swagger-ui-bundle.js`, `swagger-ui-standalone-preset.js`, `index.js` e `index.css`.
3. `index.js` apunta a `/openapi/v1.json`.
4. La cabecera `Content-Security-Policy` de `/swagger*` permite scripts propios e inline, estilos inline, imágenes `data:`, prohíbe `object-src`, fija `base-uri 'self'` y `frame-ancestors 'none'`.
5. En Chromium (Playwright 1.64.1, modo headless) la página cargó sin errores de consola ni avisos de CSP, renderizó las cinco etiquetas acordadas y mostró las 19 operaciones. El título mostrado fue `G1 Identity API 1.0.0 OAS 3.1` (Swagger UI añade el sufijo `OAS 3.1`).

La ejecución en navegador se realizó desde un directorio temporal fuera del repositorio; no se añadieron dependencias ni archivos de DEV5.

## 4. Salvedades de alcance

- El paso 2 de `quickstart.md` (build de `src/G1.Identity.Mock.Ui`) pertenece a T004 de DEV5 y aún no está implementado. No afecta a US1: Swagger UI se sirve desde el host con `Swashbuckle.AspNetCore.SwaggerUI`.
- El contrato documenta las 19 operaciones acordadas, pero DEV2–DEV5 aún no han implementado sus endpoints. Por ello, pulsar **Try it out** en operaciones ajenas a la documentación devolverá `404` hasta que se integren esas tareas; no se han creado endpoints falsos ni definiciones duplicadas.
- No se han resuelto D-001, D-012, D-016 ni la elección definitiva de proveedor de persistencia; ADR-0002 sigue limitada a desarrollo, demostración y pruebas.
- Esta validación cubre solo US1. La trazabilidad completa de SC-001 a SC-012 corresponde a T065 y no se marca aquí como completada.

## 5. Conclusión

- **SC-001** (contrato utilizable por consumidores desde la documentación): verificado mediante documento runtime equivalente, 19 operaciones visibles y ejemplos de éxito/error.
- **SC-006** (documentación disponible solo en Development/Testing, validada en CI): verificado en host real, en pruebas automatizadas y en el pipeline mediante Redocly, oasdiff y la comprobación de la copia incrustada.

US1 queda verificada de forma aislada. No se inicia US2.

## 6. Validación US6 — DEV5 (T057)

- **Fecha y referencias:** 2026-12-01. Las pruebas locales se ejecutaron sobre `a398726` en `dev5/ui-e2e`; la evidencia de CI de la PR #11 corresponde a `df037e1`. La rama común está en `7c195b2`.
- **Alcance:** secciones [10 y 11 de `quickstart.md`](../../specs/001-g1-identidad-contrato-mock/quickstart.md#10-pruebas-automatizadas). La prueba OAuth usa el proveedor real de DEV2 (`6464dce`) en un worktree separado. El proveedor sirve el build DEV5 y el listado DEV3; el callback de prueba comparte origen con el proveedor. Véase el [README E2E](../../tests/G1.Identity.E2E/README.md#flujo-oauth-con-proveedor-externo-t053t070).
- **Estados:** *Aislada* = prueba o revisión local con alcance limitado; *Integrada* = recorrido o llamada HTTP real entre componentes, con el entorno indicado; *Pendiente de CI* = falta evidencia de la automatización requerida; *Bloqueada* = falta una implementación o comprobación de aceptación. Una evidencia parcial no cierra el requisito.

### §10. Matriz de requisitos

| Requisito | Estado | Evidencia y límite |
| --- | --- | --- |
| US6.1 / FR-046 / SC-002: éxito y error por operación, validados contra OpenAPI | Bloqueada | `OpenApiDocumentTests.AllNineteenOperationsHaveSuccessAndErrorExamples` valida los ejemplos; solo las ocho operaciones indicadas abajo tienen ambas respuestas HTTP validadas con `ContractResponseAssertions`. La CI de `df037e1` pasó con la cobertura disponible; T052 sigue pendiente. |
| US6.2 / FR-047 / SC-005: flujo E2E | Bloqueada | Los cuatro métodos de `AuthorizationFlowSpecs` pasaron con DEV2 `e34a82f` y DEV1 `9e31285`, tanto en mismo origen como entre puertos (§8). `/me` con Bearer devolvió `404`; sigue pendiente la cobertura exigida en CI, incluido el segundo navegador programado (T056). |
| US6.3 / FR-048 / SC-006: detección de incompatibilidades | Pendiente de CI | Redocly y oasdiff pasaron en la CI de `df037e1`; el control negativo de oasdiff se verificó localmente (§11). Falta verificar en CI el proceso de versión o nota de migración ante una ruptura. |
| US6.4 / NFR-005 / SC-008: WCAG 2.1 AA, teclado y lector de pantalla | Integrada (parcial) | Los tres errores HTML de DEV1 `9e31285` pasaron en Chromium con axe y contraste (§9). Los cuatro casos aislados del selector cubren teclado, foco y axe. La exploración con NVDA cubrió selección y confirmación; falta aplicarla a los tres errores del host. |
| FR-049 / SC-001 / NFR-001: guía y primer `/me` en ≤15 min | Bloqueada | La [guía](guia-consumo-identidad.md) describe OIDC, PKCE, tokens, roles, permisos, errores, fixtures y sustitución. Falta reproducir desde un clon un `200` autenticado en `/me`. |
| FR-050: README y CHANGELOG | Aislada | [README E2E](../../tests/G1.Identity.E2E/README.md), instrucciones de T061 en el [README de contrato](../../tests/G1.Identity.ContractTests/README.md#rendimiento-local-de-me-t061) y [CHANGELOG del contrato](CHANGELOG-contrato.md) v1.0.0. Esta revisión no cambia el contrato. |
| FR-051: simulaciones, integración y decisiones pendientes | Aislada | Guía, CHANGELOG y README E2E distinguen Vite, el arnés de Kestrel y DEV2 real; quedan abiertas D-001 y D-016, entre otras decisiones documentadas. |
| FR-052 / SC-009: ejemplos ficticios y escaneo | Aislada | `MockFixturesTests.GetMockPersonasReturnsContractSchemaAndAll15SeededPersonasWithoutTokenCases` verifica el conjunto ficticio; `SecurityHeadersAndSecretScanTests.RepositoryDoesNotContainPrivateKeysOrProviderTokens` pasó localmente y el paso de escaneo pasó en ambas ejecuciones de CI de `df037e1`. |
| SC-003 / T055 / T072: compatibilidad y sustitución | Aislada | `ProviderSmokeTests` verifica SQLite; `ProviderSubstitutionTests.SameConsumerAcceptsBothProvidersAndRejectsPreviousTrustSettings` verifica el cambio de configuración de confianza. Falta aceptación con consumidores reales; D-016 sigue abierta. |
| SC-004: errores estables sin trazas ni secretos | Aislada | `ErrorMappingTests`, `StableErrorCodesTests` y `AuthorizationTests`; falta completar la cobertura HTTP por operación (tabla siguiente). |
| FR-036 / T070: almacenamiento del selector | Integrada | `TokenStorageSpecs` cubre demo, build sin contexto y POST real del selector. `AuthorizationFlowSpecs` verifica ausencia de almacenamiento web y cookies propias durante el canje real; las tres cookies observadas fueron de flujo, antiforgery y sesión, emitidas por el servidor. |
| NFR-008: contrato <5 min y E2E <10 min en CI | Pendiente de CI | Tiempos locales de la ejecución con DEV2: contrato 13,1 s y E2E 27,2 s. Falta medir el entorno de CI exigido. |
| NFR-002 / SC-007 / T061: p95 de `/me` <200 ms | Bloqueada | `PerformanceTests` está preparada. `GET /api/v1/identity/me` con Bearer emitido por DEV2 `e34a82f` devolvió `404` en los dos escenarios locales; cero muestras y ningún p95. `/connect/userinfo` es otra operación. |
| SC-010: revocación, refresh y expiración del access token | Integrada (parcial) | Con DEV2 `e34a82f`, `AuthorizationFlowSpecs` comprobó rotación, revocación de cero bytes y logout POST en sesiones distintas; el refresh correspondiente se rechazó con `400 invalid_grant`. `SessionEndpointTests` usa identidad de prueba para sesiones de G1. Falta medir por separado la expiración del access token en el consumidor. |
| SC-011: audiencias y rechazo en el consumidor | Integrada (parcial, worktree DEV2) | `TokenAudienceTests` y `TokenValidationTests` comprobaron `identity-api`, `client_id` y rechazo con audiencia distinta en un consumidor de prueba. Falta evidencia de G2/G3/G4. |
| SC-012: UserInfo propio y sin endpoint de contacto ajeno | Integrada (parcial, worktree DEV2) | `TokenValidationTests.AuthorizationCodeWithS256EmitsValidatedAccessAndIdTokensAndUserInfo` y sonda HTTP `200` para el sujeto autenticado. Falta cerrar T071 y la cobertura de error y esquema de UserInfo. |

### §10. Comprobación manual exploratoria del selector (T054)

Según la persona que realizó la prueba con **NVDA en Windows y Chrome**,
el lector leyó el contenido del selector y anunció las opciones al navegar
por teclado. La persona eligió **Ana Entrenadora** y escuchó la confirmación.
Informó de alguna vacilación ocasional del lector de pantalla, sin identificar
una incidencia reproducible.

La comprobación se limita a ese recorrido. No acredita conformidad exhaustiva
con WCAG 2.1 AA ni cubre todas las combinaciones de teclado.

### §10. Matriz de las 19 operaciones

*Aislada* en sesiones, catálogos y fixtures significa HTTP real en el host del arnés de contrato, con la identidad o la persistencia que instala cada suite. *Integrada* en OIDC significa HTTP real en el worktree de DEV2; sus aserciones de comportamiento y contenido no sustituyen la validación de éxito y error contra OpenAPI exigida por T052.

| Operación | Estado | Evidencia y cobertura pendiente |
| --- | --- | --- |
| `getOpenIdConfiguration` | Integrada (parcial) | `AuthorizationFlowSpecs` y `OpenIddictConfigurationTests.DiscoveryAndJwksAreAvailableWithoutPersonaAuthentication`: `200` y metadatos. Falta caso de error documentado y validación de esquema. |
| `getJsonWebKeySet` | Integrada (parcial) | Mismas pruebas: `200`, claves RSA y validación de firma en navegador/arnés. Falta caso de error documentado y validación de esquema. |
| `authorize` | Integrada (parcial) | `AuthorizationFlowSpecs`: callback en mismo origen y entre orígenes con DEV1 `9e31285`; `PkceFlowTests`: rechazo de cliente, redirect URI o PKCE inválidos. Falta cierre contractual. |
| `exchangeToken` | Integrada (parcial) | `AuthorizationFlowSpecs`, `TokenValidationTests` y `RefreshTokenFlowTests`: `200` en canje/rotación, `400 invalid_grant` por reutilización. Falta validación normativa de éxito y error. |
| `getUserInfo` | Integrada (parcial) | `TokenValidationTests` y sonda HTTP: `200` para el sujeto del token. Faltan prueba contractual de error y validación de esquema. |
| `revokeToken` | Integrada (parcial) | `AuthorizationFlowSpecs.RevocationRejectsActiveRefreshToken`: con DEV2 `e34a82f`, `200` con cero bytes. El refresh revocado dio `400 invalid_grant` en **el endpoint de token**. Falta validar un error de revocación contra OpenAPI. |
| `logoutOidc` (GET) | Integrada (parcial) | `LogoutFlowTests`: `302` con estado, refresh posterior rechazado y `400` con redirect no registrado. Falta validación contractual de respuestas. |
| `logoutOidcPost` (POST) | Integrada (parcial) | `AuthorizationFlowSpecs.LogoutClearsSessionAndRejectsRefreshToken`: `302` con `Location` y `state` correctos, eliminación de la cookie y rechazo del refresh. `LogoutFlowTests` solo envía GET. Falta cobertura contractual de POST; T043 sigue pendiente. |
| `getCurrentIdentity` | Bloqueada | `/me` no está implementado en las referencias inspeccionadas; Bearer real devuelve `404`. |
| `getUserSummary` | Bloqueada | Falta endpoint DEV3; `AuthorizationTests` verifica políticas por separado. |
| `lookupUsers` | Bloqueada | Falta endpoint DEV3; `AuthorizationTests` verifica políticas por separado. |
| `listSessions` | Aislada | `SessionEndpointTests.OwnSessionsCanBeListedAndRevokedButForeignSessionsAreHidden` y `SessionOperationsRejectAnonymousRequestsWithContractProblem`: `200` y `401`, contra esquema. |
| `revokeSession` | Aislada | Mismas pruebas: `204` sin cuerpo, `401` y `404` contra esquema. |
| `revokeAllSessions` | Aislada | `SessionEndpointTests.RevokeAllKeepsCurrentSessionAndLogoutRevokesIt` y `SessionOperationsRejectAnonymousRequestsWithContractProblem`: `204` sin cuerpo y `401` contra esquema. |
| `logoutCurrentSession` | Aislada | Mismas pruebas: `204` sin cuerpo y `401` contra esquema. |
| `listRoles` | Aislada | `CatalogTests.RoleCatalogPublishesTheTenSharedCodesAndSupportsEtag` y `CatalogRequiresAuthenticationWithDocumentedProblem`: `200` y `401` contra esquema. |
| `listPermissions` | Aislada | `CatalogTests.PermissionCatalogPublishesOnlyTheThreePermissionsOwnedByG1` y `CatalogRequiresAuthenticationWithDocumentedProblem`: `200` y `401` contra esquema. |
| `listMockPersonas` | Aislada | `MockFixturesTests.GetMockPersonasReturnsContractSchemaAndAll15SeededPersonasWithoutTokenCases` y `MockEndpointsReturnNotFoundOutsideDevelopmentAndTesting`: `200` y `404` contra esquema. El listado también sirvió al recorrido OAuth. |
| `resetMock` | Aislada | `MockFixturesTests.PostMockResetIsIdempotentClearsRuntimeStateAndReseedsWithoutDuplicates` y `MockEndpointsReturnNotFoundOutsideDevelopmentAndTesting`: `204` sin cuerpo y `404` contra esquema. |

### §11. Contrato y CI

| Comprobación | Resultado |
| --- | --- |
| Redocly CLI `2.83.0` | OpenAPI válido, 0 errores y 5 avisos preexistentes: dos sobre localhost, dos por falta de `4XX` en descubrimiento/JWKS y uno por falta de `2XX` en autorización. |
| oasdiff `1.41.0` | Sin cambios frente a `origin/001-g1-identidad-contrato-mock`, base del workflow. Frente a `origin/main` (`8c03ee1`), base indicada en quickstart, hay diferencias estructurales sin rupturas detectadas. |
| Control negativo de oasdiff | Eliminar `GET /me` en una copia temporal produjo `api-path-removed-without-deprecation`, salida `1`. El contrato versionado quedó intacto. |
| Copia runtime | `export-openapi.sh check` falló en Windows por CRLF en la copia de trabajo: el bundle Redocly y la copia incrustada son idénticos al normalizar los finales a LF. `SwaggerAvailabilityTests` pasó. |
| GitHub Actions | Las ejecuciones [`push`](https://github.com/adrianpascualdev/DCU/actions/runs/46545878490) y [`pull_request` de la PR #11](https://github.com/adrianpascualdev/DCU/actions/runs/46545884486) para `df037e1` concluyeron correctamente. Resumen por ejecución: **187 detectadas, 185 aprobadas, 0 fallidas y 2 omitidas**. |

La CI ejecutó Chromium con `G1_RUN_SELECTOR_E2E=1`, sin proveedor OAuth
externo ni `/me` autenticado. Por eso se omitieron `AuthorizationFlowSpecs`
(requiere el proveedor externo) y `PerformanceTests` (requiere `/me` con
autenticación real). La ejecución integrada con DEV2 de la sección siguiente
fue local y temporal. Sigue pendiente la ejecución programada en otro navegador.

### Ejecuciones locales

| Comando / modo | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: |
| `dotnet test --solution G1.Identity.slnx -c Release --no-build`, `G1_RUN_SELECTOR_E2E=1`, sin proveedor externo | 185 | 0 | 2: OAuth real y T061 |
| Mismo comando con `G1_OIDC_ORIGIN=https://localhost:3000` (worktree DEV2) | 186 | 0 | 1: T061 |

El build Release terminó con 0 avisos y 0 errores. En el modo con DEV2 se
ejecutaron 169 casos de contrato, 7 de compatibilidad y 10 E2E con éxito.
**T057 queda abierta** hasta completar la cobertura contractual, el recorrido
Playwright con `/me`, la revisión manual de los errores del host y la
ejecución programada en otro navegador. T053 sigue pendiente del recorrido
completo y T061, de un `/me` autenticado que permita medir el p95.

## 7. Auditoría de idioma y recursos (T062)

| Ámbito | Evidencia |
| --- | --- |
| .NET | [`IdentityMessages.resx`](../../src/G1.Identity.Mock/Resources/IdentityMessages.resx) contiene claves en inglés y mensajes en castellano. El recurso está asociado al proyecto y lo consumen `ErrorCatalog` y la validación de configuración. No se modificó. |
| React | `App.tsx` y `PersonaSelector.tsx` consumen [`SelectorMessages.resx`](../../src/G1.Identity.Mock.Ui/src/localization/SelectorMessages.resx), importado por Vite. El catálogo contiene 18 claves en inglés y textos en castellano, incluidos anuncios y confirmación con el nombre de la persona. Las claves y los campos del formulario se conservan. `index.html` mantiene el título en castellano y `lang="es"`. |
| Pruebas | `SelectorMessageSpecs` comprueba en Chromium el consumo del catálogo, la interpolación como texto y el rechazo de claves ausentes o duplicadas, valores vacíos y ausencia del marcador de nombre. El usuario recibe un aviso en castellano; el diagnóstico queda en la consola. `AccessibilitySpecs` y `TokenStorageSpecs` cubren la regresión del selector y su entrega al host. |

En Release, con `G1_RUN_SELECTOR_E2E=1`, se detectaron 15 pruebas E2E:
14 aprobadas, 0 fallidas y 1 omitida (`AuthorizationFlowSpecs`, sin proveedor
externo). Pasaron los cinco casos del catálogo, los cuatro de accesibilidad y
los cuatro de almacenamiento. `typecheck` y el build de la UI también pasaron.
La regresión de contrato registró 169 aprobadas, 0 fallidas y 1 omitida
(`PerformanceTests`, sin `/me` autenticado). Esta evidencia cubre el idioma y
el consumo de recursos de DEV5; no sustituye la revisión contractual de DEV1
de la guía y el CHANGELOG.

## 8. Ciclo de sesión OAuth (T053)

Se ejecutaron los cuatro métodos de `AuthorizationFlowSpecs` uno a uno
contra DEV2 (`6464dce`), con una instancia en memoria por método y Chromium
Playwright 1.64.1. El lanzador temporal sirvió el build de `6063b9a`; no se
cambió el código de DEV2. Resultados válidos del entorno: **3 aprobadas,
1 fallida y 0 omitidas**. Pasaron el caso previo de PKCE y reutilización del
código, la rotación con rechazo del refresh anterior y el logout por POST.

En esa ejecución, el refresh revocado dio `400 invalid_grant`, pero el
`200` de revocación devolvió `{}` (2 bytes). Hubo cuatro intentos fallidos
antes de llegar al proveedor: tres por conexión rechazada y uno por falta
de memoria al arrancar Playwright.

| Regresión local en Release, sin proveedor externo | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: |
| E2E con `G1_RUN_SELECTOR_E2E=1` | 14 | 0 | 4 OAuth |
| Contrato | 169 | 0 | 1 rendimiento |
| Compatibilidad | 7 | 0 | 0 |

### Revalidación con PR #17 y PR #19

En una composición temporal con DEV2 `e34a82f`, DEV1 `9e31285`,
listado DEV3 `43f197e` (incluido en DEV2) y selector DEV5 `14636b3`,
se ejecutaron los cuatro métodos existentes en Chromium, uno por proceso
nuevo del proveedor. El binder publicado por DEV1 incluye la búsqueda por
referencia de DEV2. El lanzador solo compone el host, mapea el listado
y sirve el callback de prueba.

| Proveedor y cliente | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: |
| Proveedor y cliente en `https://localhost:3000` | 4 | 0 | 0 |
| Proveedor en `https://localhost:7180` y cliente en `https://localhost:3000` | 4 | 0 | 0 |

En ambos escenarios pasaron PKCE S256, canje y reutilización del código,
rotación del refresh, revocación y logout POST. `/connect/revoke` respondió
`200` con **cero bytes**, y el refresh posterior fue rechazado con
`400 invalid_grant`. No hubo `429`, errores TLS ni fallos de conexión en
estas ocho ejecuciones.

Una comprobación exploratoria separada completó el selector alojado solo
con teclado. El formulario usó `form-action 'self'` en mismo origen y
`form-action 'self' https://localhost:3000` entre orígenes; el POST del
selector devolvió `303` con `form-action 'self'` en ambos casos. Chromium
llegó al callback `200` sin errores de `form-action`. El Bearer emitido por
el proveedor obtuvo `404` en `/api/v1/identity/me` en los dos escenarios.
T053, T057 y T061 siguen abiertas.

## 9. Accesibilidad de los errores del host (T054)

En `dev5/ui-e2e` sobre `04cac29`, se ejecutaron en Chromium los tres casos
optativos de `HostedSelectorErrorDocumentIsAccessible`. El arnés usó
respuestas reales de Kestrel en `Testing`. Los tres devolvieron los estados
`400`, `403` y `503` esperados y pasaron las aserciones de caché, correlación
y seguridad. **Resultado: 0 aprobadas, 3 fallidas y 0 omitidas.** Las tres
respuestas tenían cuerpo vacío; no se llegó a ejecutar axe-core.

La regresión habitual en Release conservó los cuatro casos React de
accesibilidad: **E2E 14 aprobadas, 0 fallidas y 7 omitidas** (4 OAuth y 3
errores del host); **contrato 169/0/1** (rendimiento omitido);
**compatibilidad 7/0/0**. El build de la UI y el de .NET pasaron.

Al repetir los tres casos con DEV5 `14636b3` y el backend DEV1 `9e31285`,
los estados, cabeceras, CSP estricta y estructura HTML pasaron. Los tres
casos se detuvieron al buscar el mensaje visible: Playwright rechazó
`RegexOptions.CultureInvariant`. El ajuste DEV5 elimina esa opción y exige
la orientación de recuperación correspondiente a cada estado.

| Estado | Verificación de la instrucción visible | Resultado tras el ajuste |
| --- | --- | --- |
| `400` | Reiniciar el acceso tras una solicitud inválida o vencida. | Aprobada |
| `403` | Volver a elegir una persona; `Tab` y `Enter` disparan el POST nativo. | Aprobada |
| `503` | Volver a intentarlo más tarde, incluso sin el build React publicado. | Aprobada |

**3 aprobadas, 0 fallidas, 0 omitidas.** Cada caso verificó `text/html`
no vacío, `lang="es"`, título, `main`, `h1`, mensaje visible, cabeceras de
seguridad y contraste; axe-core no encontró infracciones WCAG 2.1 AA en
los documentos auditados. No se ejecutó NVDA en esta revalidación; falta
comprobar la lectura de las tres páginas.

La CI habitual establece `G1_RUN_SELECTOR_E2E=1`, pero no configura
`G1_RUN_SELECTOR_ERROR_A11Y`, `G1_OIDC_ORIGIN` ni el entorno de T061. Los
casos de error del host, OAuth real y rendimiento se omiten mediante sus
condiciones de ejecución.

Con `14636b3` y el ajuste DEV5, el typecheck, el build React y el build .NET
Release pasaron. La regresión sin las opciones de integración registró
**E2E 14/0/7**, **contrato 169/0/1** y **compatibilidad 7/0/0**
(aprobadas/fallidas/omitidas). La primera copia de la regresión se creó
con `git archive`: el escaneo de secretos no encontró el directorio
`.git` y falló. La suite de contrato completa pasó al repetirla en el
checkout con Git.

## 6. Trazabilidad SC consolidada (2026-12-12)

> **Documento histórico del candidato `5a03e95`.** La trazabilidad vigente está en
> [`quickstart.md`](../../specs/001-g1-identidad-contrato-mock/quickstart.md) (2026-12-13)
> y [`validacion-integracion-final.md`](./validacion-integracion-final.md), con T083
> **34/34** contractual, incluida la cookie de sesión dedicada A35.

Estado sobre el candidato `dev1/integracion-g1-2.0.0@5a03e95` con SDK
`10.0.405` y runtime `10.0.16`. **Ningún SC bloqueado por T083 se marca como
cumplido.**

| SC | Estado | Evidencia / bloqueo |
| --- | --- | --- |
| SC-001 | Parcial | Quickstart actualizado; falta recorrido cronometrado desde un clon |
| SC-002 | Parcial | ContractTests 398/397/1; matriz 2.0.0 por operación pendiente |
| SC-003 | Parcial | CompatibilityTests 8/8; proveedor real/Azure pendiente |
| SC-004 | Bloqueado | T083: 8 desviaciones de estado HTTP |
| SC-005 | Parcial | E2E aislado Chromium/Firefox; E2E OAuth real pendiente |
| SC-006 | Cumplido | Redocly + oasdiff 4/4; T078/PR36 |
| SC-007 | Bloqueado | `PerformanceTests` omitido; sin p95 |
| SC-008 | Parcial | 6 pruebas de accesibilidad; 3 de error omitidas |
| SC-009 | Cumplido | Escaneo de secretos en CI |
| SC-010 | Parcial | Revocación/refresh en ContractTests; E2E real pendiente |
| SC-011 | Parcial | Emisión correcta; `/me` acepta audiencias de módulo |
| SC-012 | Parcial | Minimización validada; T083 en contactos |
| SC-013 | Parcial | Cinco clientes validados; `cli_mock_spa` aislado de Production; retirada de secreto pendiente DEV2 |
| SC-014 | Parcial | Una audiencia/scope por emisión; rechazo cruzado incompleto |
| SC-015 | Cumplido | Permisos explícitos sin deducción por roles |
| SC-016 | Parcial | Tres endpoints con esquema/auditoría; T083 en 401/403 |
| SC-017 | Parcial | Servicio sin `sid`; `/me` 401 vs 403 |
| SC-018 | Cumplido | `openapi.v1.yaml` + `openapi.v2.yaml`; T078 |

La matriz detallada de T083 está en [`validacion-t083-integrada.md`](./validacion-t083-integrada.md).

## 10. Trazabilidad SC actualizada (2026-12-20)

- **Candidato validado**: `dev1/integracion-g1-2.0.0-definitiva@71173d4` (PR #41, sin fusionar).
- **Quickstart limpio**: clon sin `bin`/`obj`/`node_modules`; SC-001 medido en **42 segundos**
  desde el clon hasta el primer `GET /api/v1/identity/me` `200`.
- **Evidencia detallada**: [`cierre-dev1-t093-t064-t065.md`](./cierre-dev1-t093-t064-t065.md).
- **Resultados base**: Build Release 0 avisos/0 errores; ContractTests **467/466/1** (T061
  ejecutada aparte **1/1**, p95 **1.650 ms**); Compatibility **8/8**; E2E Chromium y Firefox
  **28/22/6/0** cada uno; `AuthorizationFlowSpecs` **6/6**; T083 **34/34**; Redocly v2/v1
  válidos (6/5 avisos); `export-openapi.sh all` OK; oasdiff: **5 incompatibilidades intencionadas + 1 corrección contractual pre-publicación** de UserInfo; comprobación estricta de las seis diferencias documentadas.

| SC | Estado | Evidencia real | Límite / seguimiento |
| --- | --- | --- | --- |
| SC-001 | **Cumplido localmente** | Quickstart completo desde clon limpio; `/me` `200` a los **42 s** (≤15 min) | Aceptación de consumidor G2/G3/G4 y conformidad formal externas |
| SC-002 | **Contrato validado; matriz T052 abierta** | `openapi.v2.yaml`: 23/23 operaciones con ejemplos; `OpenApiDocumentTests` conserva las 19 operaciones v1 por método/ruta y enumera cuatro adiciones; ContractTests local DEV2 470/469/1 | T052 conserva la validación HTTP de éxito/error contra esquema por operación; esta rama aún no tiene CI remota. Evidencia: `validacion-dev2-t052-userinfo.md` |
| SC-003 | **Cumplido localmente** | `CompatibilityTests` 8/8 y prueba de sustitución de proveedor/configuración | Proveedor real/Azure fuera del alcance local |
| SC-004 | **Cumplido localmente** | T083 34/34 con tokens reales; `ContractResponseAssertions` contra `openapi.v2.yaml`; errores `application/problem+json` | Conformidad formal de DEV2/DEV4 pendiente |
| SC-005 | **Cumplido en navegadores locales** | Chromium y Firefox 28/22/6/0; `AuthorizationFlowSpecs` 6/6 con host y callback HTTPS reales | La ejecución programada de esta rama en `main` no ha ocurrido (T056 abierta) |
| SC-006 | **Cumplido** | Redocly v1/v2 válidos; oasdiff reconoce cinco incompatibilidades intencionadas y una corrección contractual de UserInfo; `openapi.v1.yaml` histórico intacto; runtime sirve 2.0.0 | Resultado actualizado en `validacion-dev2-t052-userinfo.md` |
| SC-007 | **Cumplido localmente** | T061 1/1 con Bearer real: **p95 = 1.650 ms**, n=100, 5 calentamientos | Condiciones de host local; no es medición de producción |
| SC-008 | **Cumplido localmente** | E2E con `G1_RUN_SELECTOR_ERROR_A11Y=1` en Chromium y Firefox (22 correctas/6 omitidas de Authorization por diseño); evidencias NVDA T054 consolidadas | Aceptación manual/formal de T054 sigue fuera de DEV1 |
| SC-009 | **Cumplido** | Escaneo de secretos sin hallazgos en CI local y remota; `git grep` final sin coincidencias | — |
| SC-010 | **Cumplido localmente** | Revocación de sesión/refresh y expiración/rotación en `RefreshTokenFlowTests`, `LogoutFlowTests` y `AuthorizationFlowSpecs` 6/6; `Fail`/reuse 400 `invalid_grant` | Medición de expiración de access token en consumidor externo no aplica al mock local |
| SC-011 | **Cumplido localmente** | `TokenAudienceTests`, `IntegrationAuthorizationTests` y T083 validan audiencias `identity-api`, `deportiva-api`, `socios-api`, `g4-api` y rechazo cruzado | D-016 cerrada por acuerdo; aceptación formal de cada API consumidora externa |
| SC-012 | **Cumplido localmente** | `/connect/userinfo` solo devuelve identidad propia y `email`/`email_verified` con scope; contactos solo por `POST /contacts/lookup` con permiso, consentimiento y T083 34/34 | Aceptación formal de DEV4/DEV5 sobre minimización |
| SC-013 | **Cumplido localmente** | Cinco clientes intergrupales alineados en contrato/config/registro; `cli_mock_spa` aislado de Production y pruebas 8/8 de compatibilidad | Retirada formal de secretos/aceptación DEV2 fuera de este cierre |
| SC-014 | **Cumplido localmente** | Una audiencia y un scope de recurso por token; `IntegrationAuthorizationTests` y T083; refresh deshabilitado en clientes web | Conformidad formal pendiente de DEV2 |
| SC-015 | **Cumplido** | Permisos explícitos por audiencia sin deducción por roles; `AuthorizationTests` + `AuditTests` dentro de ContractTests 467/466/1 | — |
| SC-016 | **Cumplido localmente** | Tres endpoints intergrupales con esquema, auditoría y minimización; T083 34/34; pruebas HTTP de contrato | Conformidad formal DEV3/DEV4/DEV5 pendiente |
| SC-017 | **Cumplido localmente** | Tokens de servicio sin `sid`, rechazados en endpoints de usuario; cookie dedicada A35 validada; T083 34/34 | Aceptación formal de seguridad de DEV2/DEV4 |
| SC-018 | **Cumplido** | `openapi.v1.yaml` histórico preservado y `openapi.v2.yaml` validado/publicado en runtime; Redocly y oasdiff con seis resultados documentados (cinco incompatibilidades intencionadas y una corrección de respuesta UserInfo) | Cierre formal de tareas/PR pendiente de revisión y merge |

**Lectura:** SC-001, SC-005, SC-007 y SC-008 tienen evidencia local reproducible; los límites
externos (aceptación de consumidores reales, revisión formal y ejecución programada de la rama
en `main`) se mantienen explícitos y no se convierten en cumplidos por inferencia.

### Addendum DEV2 — UserInfo y T052 (2026-12-20)

La revisión `dev2/fix-userinfo-contract-t052-pr41`, basada en `fb83f3539ad6b1032b95306e1e573cde176f1dfc`, corrige la descripción v2 de UserInfo: roles son claims de tokens y `/me`, pero no hay requisito que ordene exponerlos en UserInfo; la v1 histórica ya no los declara. GET y POST están documentados y probados contra el mismo `UserInfoResponse`; POST usa formulario URL-encoded vacío y Bearer por `Authorization`. Los 401 de ambos verbos son sin cuerpo y con `WWW-Authenticate`.

T052 se actualiza al contrato vigente v2 (23 operaciones): se conserva el crosswalk de las 19 operaciones de v1 por método/ruta, se agregan las tres operaciones intergrupales y POST UserInfo, y se mantiene `openapi.v1.yaml` intacto. Los cinco cambios incompatibles intencionados siguen documentados; `oasdiff` muestra además una sexta diferencia correctiva sobre el media type 401 de UserInfo, documentada como discrepancia previa contrato/runtime, sin cambio de runtime.

Validaciones locales de esta rama: ContractTests **470/469/1**, CompatibilityTests **8/8**, grupos dirigidos DEV2 **93/93**, OpenAPI runtime/exportación OK, Redocly v2/v1 válido y oasdiff **6/6 diferencias documentadas**. T052 permanece `[ ]` porque aún no todas las respuestas HTTP de las 23 operaciones tienen aserción éxito/error contra esquema; la evidencia y los huecos están detallados en [`validacion-dev2-t052-userinfo.md`](./validacion-dev2-t052-userinfo.md).

## 11. Cierre final G1 2.0.0 (2026-12-21)

Validación ejecutada sobre la rama `dev1/cierre-final-g1-2.0.0`, basada en la
común `b0f663ecee1100baa4a022a135521078cec5f6dc` (PR #42 fusionada), con
`main` intacta en `dac8e40c32b6fc911cd527c85f20b06ba0ccf63f`. El detalle de
comandos y resultados está en
[`cierre-final-g1-2.0.0.md`](./cierre-final-g1-2.0.0.md).

### T057 — US6, secciones 10 y 11 del quickstart

| Comprobación | Resultado real |
| --- | --- |
| Build .NET Release de `G1.Identity.slnx` | Correcto, **0 avisos / 0 errores** |
| Selector UI (`npm ci`, `typecheck`, `npm run build`) | **Correcto**, React 19/TypeScript estricto y Vite |
| `G1.Identity.ContractTests` | **480 total, 479 correctas, 1 omitida (T061 sin `G1_ME_ORIGIN`), 0 fallidas** |
| `G1.Identity.CompatibilityTests` | **8/8** |
| E2E Chromium (`G1_RUN_SELECTOR_E2E=1`, `G1_RUN_SELECTOR_ERROR_A11Y=1`) | **28 total, 22 correctas, 6 omitidas OAuth por diseño, 0 fallidas** |
| E2E Firefox (mismas variables) | **28 total, 22 correctas, 6 omitidas OAuth por diseño, 0 fallidas** |
| `AuthorizationFlowSpecs` OAuth Chromium/Firefox (seis escenarios) | **6/6 correctas, 0 fallidas, 0 omitidas por navegador** |
| T061 `PerformanceTests` con host real y Bearer | **1/1**, p95 **3.652 ms** (n=100, 5 calentamientos) |
| Redocly v2 / v1 | Válidos; 6 / 5 avisos existentes, **0 errores** |
| `check-openapi-2.0.sh` con oasdiff 1.43.0 | **6/6 diferencias conocidas**, ninguna inesperada |
| `export-openapi.sh all` | **OK**; ETag publicado `"A8CC9F26A59FD9DE3226B9146D6D40D40B549AA97AFF17607DF47FFE8ED94444"`; v1 histórico conservado |
| Auditoría NuGet | **Sin paquetes vulnerables** |
| Escaneo de secretos y `git diff --check` | **Limpio** |
| Quickstart controlado §§5, 7, 8, 9 y 17 | **OK**: `/me` 200/401, sesiones/logout/revocación, catálogos/ETag/304, 15 personas/reset, verificación/delegación/contactos y límite 101 → 400 |

La CI remota de la rama publicada y la ejecución programada de `main` se
verifican en el cierre de la PR; T056 permanece abierta porque no existe un
run `event=schedule` de `main` que incluya esta integración. La matriz T052
de las 23 operaciones está completa en
[`tests/G1.Identity.ContractTests/README.md`](../../tests/G1.Identity.ContractTests/README.md).

### Trazabilidad SC final (2026-12-21)

| SC | Estado | Evidencia local | Límite externo |
| --- | --- | --- | --- |
| SC-001 | **Cumplido** | Quickstart controlado completo y SC-001 medido previamente en 42 s desde clon limpio | Aceptación de consumidor G2/G3/G4 real |
| SC-002 | **Cumplido en local** | T052: 23/23 operaciones con éxito y error HTTP validados contra `openapi.v2.yaml`; ContractTests 480/479/1 | CI remota final de la PR |
| SC-003 | **Cumplido en local** | `ProviderSubstitutionTests` y `CompatibilityTests` 8/8 | Proveedor/Azure real |
| SC-004 | **Cumplido en local** | Errores RFC 9457/OAuth, `InvalidTokenTests` 6/6 y sin trazas/secretos | — |
| SC-005 | **Cumplido en navegadores locales** | OAuth 6/6 en Chromium y Firefox; CI Chromium en push/PR | Ejecución programada de `main` bloqueada por T056 |
| SC-006 | **Cumplido** | Redocly v1/v2 sin errores; oasdiff 6/6; `openapi.v1.yaml` intacto | — |
| SC-007 | **Cumplido en local** | p95 **3.652 ms** < 200 ms, n=100 con Bearer real | Medición de producción fuera de alcance |
| SC-008 | **Cumplido en local** | `AccessibilitySpecs` 7/7 en ambos navegadores; evidencia NVDA T054 | Revisión externa |
| SC-009 | **Cumplido** | Escaneo de secretos limpio y NuGet sin vulnerabilidades | — |
| SC-010 | **Cumplido en local** | Revocación de sesión/refresh en `RefreshTokenFlowTests`/`LogoutFlowTests`; TTL por separado | Consumidor externo |
| SC-011 | **Cumplido en local** | `TokenAudienceTests`, `IntegrationAuthorizationTests` y T083 34/34 | APIs consumidoras reales |
| SC-012 | **Cumplido en local** | UserInfo propio; contactos solo por endpoint consentido y T083 34/34 | Aceptación externa |
| SC-013 | **Cumplido en local** | Cinco clientes alineados contrato/config/registro; `cli_mock_spa` aislado | Despliegue real |
| SC-014 | **Cumplido en local** | Una audiencia/scope por token y rechazo cruzado en `IntegrationAuthorizationTests` y T083 | Aceptación externa |
| SC-015 | **Cumplido** | Permisos explícitos sin deducción por roles; `AuthorizationTests`/`AuditTests` | — |
| SC-016 | **Cumplido en local** | Tres endpoints intergrupales con esquema, auditoría y minimización; T083 34/34 | Aceptación externa |
| SC-017 | **Cumplido en local** | Tokens de servicio sin `sid` y rechazados en endpoints de usuario; cookie dedicada A35 | Aceptación externa |
| SC-018 | **Cumplido** | v1 histórico preservado y v2 publicado/validado; oasdiff 6/6 conocidas | — |
