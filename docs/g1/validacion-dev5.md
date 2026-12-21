# Validación de cierre DEV5 — fase A

**2026-12-05 · DEV5 `b64b237` · host temporal [`80e6e8b`][host-integrado].**
El host se validó en un worktree detached de `origin/dev1/integracion-g1-pr17`.
Su base común era `f7e79bd`, incorpora DEV2 `774c0f4` y conserva `b64b237`
como ancestro. `AuthorizationFlowSpecs.cs` y `PerformanceTests.cs` coinciden
en ambas revisiones. Los resultados del host, fixtures y navegadores
corresponden a `80e6e8b`, no a la rama común definitiva.

La PR [#11](https://github.com/adrianpascualdev/DCU/pull/11) continúa en
Draft. El contrato de esta validación es **`1.0.0`**; el acuerdo G1 v1.1 y el
contrato técnico `2.0.0` (`fce3bf4`) siguen pendientes de ratificación.
D-001 y D-016 siguen abiertas.

## Evidencia integrada del 5 de diciembre

### Regresión Release en `80e6e8b`

Windows, Node.js `24.16.0`, npm `11.13.0`, SDK .NET `10.0.404` y Playwright
`1.64.1`. El build React precedió a restore, build .NET y publicación; el build
Release terminó con **0 avisos y 0 errores**. El host publicado en `Testing`
sirvió discovery, JWKS, listado de personas y `/identity-ui/index.html` con
sus JS y CSS. El `/me` anónimo devolvió `401 identity.session.required`.

| Suite | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| Solución Release con Chromium | 358 | 351 | 0 | 7 |
| E2E Chromium (incluida en solución) | 23 | 17 | 0 | 6 |
| E2E Firefox | 23 | 17 | 0 | 6 |
| Contrato Release independiente | 328 | 327 | 0 | 1 |
| Compatibilidad SQLite Release independiente | 7 | 7 | 0 | 0 |

Las omisiones corresponden a los seis OAuth sin orígenes configurados y a
T061 sin host configurado. Sí se habilitaron el selector y los errores
opt-in: 400/403/503 pasaron **3/3 por navegador**. T053 y T061 se ejecutaron
por separado con el host real, como se registra a continuación.

### T053: seis E2E OAuth con proveedor real

**2026-12-05, `80e6e8b`**, host OAuth/API publicado en Release y ejecutado en
HTTPS de loopback en Windows, con callback HTTPS de prueba separado. Chromium
156 y Firefox 157 usaron Playwright `1.64.1`, `cli_mock_spa` y `offline_access`.
Se reinició el host antes de cada caso para respetar el rate limiting.

| Caso `AuthorizationFlowSpecs` | Chromium, serie final | Firefox, serie final |
| --- | --- | --- |
| `HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage`: PKCE S256, rechazo del código reutilizado y almacenamiento vacío | Aprobado | Aprobado |
| `RefreshRotationRejectsPreviousToken`: rotación y rechazo del refresh anterior | Aprobado | Aprobado |
| `RevocationRejectsActiveRefreshToken`: revocación explícita de refresh | Aprobado | Aprobado |
| `LogoutClearsSessionAndRejectsRefreshToken` sin retorno: `204` | Aprobado | Aprobado |
| `LogoutClearsSessionAndRejectsRefreshToken` con retorno: `302`, `Location` registrada y `state` intacto | Aprobado | Aprobado |
| `HostedSelectorAccessTokenReadsCurrentIdentityAndRejectsRevokedSession`: `401` anónimo, `200 no-store` con Bearer sin cookies, logout API `204` y `401` con el mismo token | Aprobado | Aprobado |

En ambas variantes de logout OIDC, el GET no revocó, el POST sin antiforgery
devolvió `400` y la confirmación eliminó la cookie e invalidó el refresh
activo. El primer barrido tuvo **5 aprobadas, 1 fallida y 0 omitidas por
navegador**: el primer caso PKCE agotó el tiempo de espera de 30 s. La
repetición dirigida de ese caso pasó en ambos navegadores. La serie final
completa pasó **6 aprobadas, 0 fallidas y 0 omitidas por navegador**, sin
cambios de código entre las ejecuciones. No se determinó la causa del
timeout.

### T061: medición real de `/me`

**2026-12-05, `80e6e8b`: 1 aprobada, 0 fallidas, 0 omitidas.**
`PerformanceTests.CurrentIdentityP95IsBelow200MillisecondsAfterWarmup`
registró **p95 de 7,259 ms**, por debajo de los **200 ms** de SC-007. Se
excluyeron cinco peticiones de calentamiento y se midieron
[100 respuestas completas en orden de ejecución][muestras-t061].
El p95 es la muestra en la posición 95 al ordenar esos 100 valores.

Host y runner Release en HTTPS de loopback, WSL Ubuntu 26.04.1 y
ASP.NET Core/.NET `10.0.15`, sin suites en paralelo. Se usó un certificado
efímero con confianza limitada al proceso y un Bearer real obtenido por
PKCE para una sesión ficticia nueva, distinta de las sesiones revocadas
por los E2E. La prueba verificó `401` anónimo, `200` autenticado con la
identidad esperada y `Cache-Control: no-store`. La cifra acredita ese host
local y esas condiciones; no caracteriza producción ni la rama común.

Los resultados OAuth se transcribieron de los tres CSV originales y el
p95 del registro del runner. Se conservan aquí solo los resultados y
las latencias numéricas; los originales no se incorporan al repositorio.

## Regresión Release

**Histórico del 2026-12-03:** `3aa9774` más el diff local de cierre, sin
host OAuth/API integrado. Estas cifras no son las de `80e6e8b`.

Windows, Node.js `24.16.0`, .NET SDK `10.0.404`, Playwright `1.64.1` y
Chromium. `npm ci` en UI y E2E, typecheck y build de React, `dotnet restore`
y build Release de `G1.Identity.slnx` después de generar los assets: correctos.
Build .NET: **0 avisos y 0 errores**. Para E2E se activaron
`G1_RUN_SELECTOR_E2E=1` y `G1_RUN_SELECTOR_ERROR_A11Y=1`.

| Suite | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| Solución completa | 250 | 244 | 0 | 6 |
| Contrato | 221 | 220 | 0 | 1 |
| Compatibilidad SQLite | 7 | 7 | 0 | 0 |
| E2E Chromium | 22 | 17 | 0 | 5 |
| `AccessibilitySpecs` | 7 | 7 | 0 | 0 |
| Errores reales 400/403/503 (subconjunto, repetición dirigida) | 3 | 3 | 0 | 0 |
| `SelectorMessageSpecs` | 5 | 5 | 0 | 0 |
| `TokenStorageSpecs` | 4 | 4 | 0 | 0 |
| `AuthorizationFlowSpecs` | 5 | 0 | 0 | 5 |
| `ProviderSubstitutionTests` (subconjunto de contrato) | 1 | 1 | 0 | 0 |

Las ejecuciones dirigidas repiten casos de las suites completas. El tiempo
local fue 11,7 s para la suite de contrato independiente y 24,9 s para el
proyecto E2E dentro de la ejecución de solución; esos tiempos no acreditan
NFR-008 para la CI con el recorrido integrado.

- **Aprobadas:** axe-core, contraste, teclado y foco en el selector; HTML
  real de Kestrel para 400/403/503, sin reproducir el timeout 403.
  Los casos del catálogo consumen `SelectorMessages.resx` y verifican
  interpolación y fallos de catálogo. Los casos del POST nativo conservan
  `requestUri`, `clientId`, `personaKey` y `__RequestVerificationToken`,
  envío único y almacenamiento web vacío. No hay diferencias en
  `src/G1.Identity.Mock.Ui/` desde `f5cf082`.
- **Omitidas:** cuatro flujos OAuth por falta de `G1_OIDC_ORIGIN`; el quinto,
  por falta de ese proveedor y de `G1_ME_ORIGIN`; T061, por falta de host
  configurado. No se registraron muestras ni p95. El control negativo de
  configuración de T053 rechazó deliberadamente `/a/..` antes de contactar
  con el proveedor; se ejecutó aparte y no es una ejecución E2E de T053.
- **Requisitos de host para repetir:** host HTTPS local que sirva el build y las personas,
  proveedor OIDC de desarrollo con `cli_mock_spa`, callback HTTPS registrado,
  PKCE S256 y sesión G1 compartida con la API que valide el Bearer y monte
  `/me` y el logout. Para T061: `G1_ME_ORIGIN`, `G1_ME_ACCESS_TOKEN` efímero
  de una persona ficticia y `G1_ME_USER_ID`. La medición exige 5
  calentamientos, 100 respuestas completas y p95 <200 ms. Un `404` con el
  entorno configurado falla; no hay muestras en ese caso.
- **Manual:** NVDA previo del selector fue exploratorio. En el 400 se confirmó
  el anuncio del título, H1 y recuperación; faltan región principal y foco.
  No hay evidencia manual completa de 403 ni 503. Sigue el
  [procedimiento E2E][nvda] para completar la comprobación. El resultado
  axe/teclado no sustituye esa aceptación manual.

## Criterios de cierre

| Tarea | Hecho y verificado | Pendiente o bloqueo | Responsable |
| --- | --- | --- | --- |
| T004 | React 19, TypeScript estricto, Vite, `npm ci`, typecheck y build. | Proponer cierre técnico; registro formal en `tasks.md`. | DEV5 / DEV1 |
| T029 | Selector La Safor, foco visible, teclado y axe; sin almacenamiento de tokens. | Proponer cierre técnico del selector; confirmación visual de DEV1. Publicación de host es T030. | DEV5 / DEV1 |
| T053 | **Evidencia de aceptación disponible en host temporal:** 6/6 en Chromium y Firefox sobre `80e6e8b`. | Aceptación formal y validación en la común definitiva pendientes; falta SC-005 en CI. | DEV5 / DEV2 / DEV1 |
| T054 | Selector y errores 400/403/503 pasan axe, contraste y comprobaciones de teclado/foco aplicables. Evidencia NVDA parcial del 400. | Abierta: completar y registrar la revisión manual. | DEV5 / persona revisora |
| T057 | Regresión Release y recorrido OAuth integrado local; comprobaciones §§10–11 registradas. | Abierta: cobertura de las 19 operaciones (T052), evidencia de OAuth en CI (T056) y aceptación de T054. | DEV5 / DEV1 / DEV4 |
| T058 | Guía revisada: generación de cliente, PKCE, D-003/D-016/D-017 y revocación. | Revisión contractual DEV1; SC-001 requiere un consumidor G2/G3/G4 con `/me` 200 en ≤15 min. | DEV5 / DEV1 / consumidor |
| T061 | **Evidencia de aceptación disponible en host temporal:** p95 de 7,259 ms sobre `80e6e8b`, con 100 muestras. | Aceptación formal y validación en la común definitiva pendientes. | DEV5 / DEV2 / DEV1 |
| T062 | Textos de interfaz en castellano, identificadores en inglés; recursos `.resx` de UI y host, catálogo UI verificado en Chromium. | Proponer cierre técnico; registro formal. | DEV5 / DEV1 |
| T063 | CHANGELOG `1.0.0`, decisiones provisionales y política de incompatibilidades revisados. | Aprobación de exactitud contractual. | DEV5 / DEV1 |
| T070 | Cuatro pruebas del selector y el flujo real de T053 comprueban que la UI no guarda tokens ni crea cookies propias. El arnés realiza el canje fuera del navegador. | Proponer cierre técnico del selector. D-001 abierta. | DEV5 / DEV1 |
| T072 | Mismo consumidor acepta ambos proveedores y rechaza la confianza anterior cambiando emisor, cliente y claves en transporte controlado. | Proponer cierre técnico de la prueba; aceptación con consumidores reales aparte. D-016 abierta. | DEV5 / DEV1 |
| T091 | Guía ampliada con clientes públicos y confidenciales, PKCE, audiencias, permisos, errores, logout, almacenamiento y transición. El selector no asumía un cliente único; se añadió evidencia E2E de `g2-web`, `g3-web` y `g4-web`. | Registro de los clientes y runtime `2.0.0` por DEV2; revisión contractual de DEV1. No se declara la `2.0.0` desplegada. | DEV5 / DEV1 / DEV2 |
| T092 | Matriz de aceptación de US6/US7 actualizada; selector 3/3 por navegador con los tres clientes públicos; regresión Release de esta rama registrada. | Endpoints intergrupales, canje real, CI y validación en runtime `2.0.0`; T054 manual y T057 siguen abiertas. US6 no se declara completada. | DEV5 / DEV1 / DEV2 / DEV3 / DEV4 |

## Contrato 2.0.0: T091 y T092 (2026-12-07)

**Base:** `dev5/contrato-2.0.0` en `5136ce5`. `98ea7fe` es ancestro. El
contrato y el acuerdo `2.0.0` se consultaron en `origin/dev1/contrato-2.0.0`
(`c1e637a`) sin fusionar ni copiar sus archivos normativos. Esta rama sigue
sirviendo el runtime `1.0.0`.

### T091: configuración y guía

La [guía de consumo](guia-consumo-identidad.md) incorpora una sección
específica de la `2.0.0` propuesta: clientes públicos y confidenciales,
parámetros de autorización y PKCE, URLs, scopes y audiencias, reparto
navegador/backend, consentimiento, sesión, errores, logout, almacenamiento y
transición desde `1.0.0`, con un ejemplo sin secretos.

No fue necesario cambiar código de producción del frontend: el selector no
fija `client_id`, no contiene `cli_mock_spa`, `offline_access`,
`refresh_token`, `client_secret`, `localStorage` ni `sessionStorage`, y recibe
el contexto del host en `#root`. Se conserva el diseño La Safor, el POST
nativo, antiforgery, CSP, recursos localizados y el comportamiento responsive.
El cambio de código se limita a la prueba E2E del selector.

### T092: evidencia ejecutada en esta rama

Windows, Node.js `24.16.0`, npm `11.13.0`, .NET SDK `10.0.404` y Playwright
`1.64.1`. Build React, `npm ci` de UI y E2E, restore y build Release: **0
avisos y 0 errores**.

| Suite Release | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| Solución con Chromium | 262 | 255 | 0 | 7 |
| Contrato independiente | 229 | 228 | 0 | 1 |
| Compatibilidad SQLite | 7 | 7 | 0 | 0 |
| E2E Chromium | 26 | 20 | 0 | 6 |
| E2E Firefox | 26 | 20 | 0 | 6 |

Las siete omisiones de la solución son T061 sin `G1_ME_ORIGIN` y los seis
flujos OAuth sin `G1_OIDC_ORIGIN`; no son fallos ni se convierten en
omisiones por esta validación. Los conteos de esta rama no son los `358/351/7`
del host integrado `80e6e8b`: esa composición incluía pruebas de DEV2 que no
están en `5136ce5`. No se reescriben los históricos de T053 ni T061.

La nueva [`ModuleClientSelectorSpecs`][module-e2e] pasó **3/3 en Chromium y
3/3 en Firefox**. Recorre `g2-web`, `g3-web` y `g4-web` en el host de pruebas
del selector, comprueba que el `client_id` llega intacto al POST y a
`/connect/authorize`, que no se añaden `offline_access` ni `refresh_token`, que
el navegador no llama a `/connect/token` y que el almacenamiento web queda
vacío. **No acredita** el registro de clientes, el canje ni los endpoints del
runtime `2.0.0`; esos siguen bloqueados por DEV2/DEV3.

Redocly `2.83.0` validó el `openapi.v2.yaml` consultado en `c1e637a` con **0
errores y 5 avisos** existentes (dos `localhost`, dos respuestas `4XX` y una
`2XX`). Es una comprobación de lectura del contrato propuesto, no la validación
final de T093 ni una prueba de runtime.

### Criterios US7 y US6

| Escenario US7 | Estado en esta rama |
| --- | --- |
| 1. Cliente público propio, PKCE S256, sin secreto ni refresh, una audiencia | Parcial: el selector reenvía los tres `client_id` y no añade refresh; falta el runtime que los registre y emita el token. |
| 2. `g3-service`/`g4-service` con Client Credentials y permisos de su audiencia | Bloqueado: DEV2 debe implementar clientes y emisión. |
| 3. Verificación de identidad con `identity.users.verify` | Bloqueado: DEV3/DEV4. |
| 4. Delegación con `sub` del tutor e ignorancia de `guardianUserId` | Bloqueado: DEV3/DEV4. |
| 5. Contactos consentidos, 1–100 `userIds` y minimización | Bloqueado: DEV3/D-021. |
| 6. Rechazo cruzado de audiencias y permisos | Bloqueado: DEV2/DEV4. |
| 7. `permissions` sin deducción desde `RolePermission` | Bloqueado: DEV2/DEV3/D-018. |
| 8. Token de servicio rechazado en endpoints de usuario | Bloqueado: DEV4. |
| 9. Códigos de error únicos de la `2.0.0` | Bloqueado: runtime `2.0.0`; la `1.0.0` conserva `identity.*`. |

| Criterio US6 | Estado |
| --- | --- |
| 1. Éxito y error por operación validados contra esquema (T052) | Abierto: la matriz de las 19 operaciones de la `1.0.0` sigue pendiente de DEV4; la `2.0.0` añade operaciones no ejecutadas. |
| 2. Playwright en Chromium y otro navegador | Cumplido en local para selector y T053 histórica; la ejecución programada de CI (T056) no está acreditada. |
| 3. CI falla ante cambio incompatible | Redocly/oasdiff locales correctos en la evidencia anterior; falta el recorrido integrado en CI. |
| 4. Selector con teclado y lector de pantalla | Automatizado 7/7; NVDA manual de T054 sigue incompleto. |

**Conclusión:** T091 queda preparada para revisión y T092 aporta evidencia
parcial comprobable. US6 y US7 **no se declaran completadas**: faltan el
runtime `2.0.0`, los tres endpoints intergrupales, la matriz contractual, la
CI integrada y la revisión manual. T054 y T057 siguen abiertas.

## Integración local de la común y T091/T092 (2026-12-10)

Merge local sin commit de `61e340f` sobre `8355577`. Se resolvió el único
conflicto en la [guía de consumo](guia-consumo-identidad.md): PR #27 fija
los errores de los tres endpoints intergrupales, mientras los existentes
conservan `identity.*`. La guía conserva el flujo PKCE y el fixture interno
`cli_mock_spa`; sus refresh históricos pertenecen al runtime `1.0.0`.
React ya recibe el cliente del host y envía el POST nativo con antiforgery.
Los permisos internos de usuario se asignarán directamente mediante
`UserPermissionAssignment` (D-018); los roles no conceden permisos. No se
verificó esa implementación. OpenAPI `2.0.0` de la común: Redocly `2.83.0`,
0 errores, 5 avisos.

### Regresión del selector y suites Release

Las refs DEV2 `475b3fd` y composición `ff8c162` se consultaron en lectura:
registran autorización para GET y POST; su fixture registra además un GET
del mismo patrón. La nueva regresión reprodujo en Firefox sobre Kestrel de
loopback `NS_ERROR_NET_ERROR_RESPONSE` y, en servidor,
`AmbiguousMatchException` con ambas rutas, antes de la corrección (1 fallo
de 1). La excepción es del enrutador, no una condición específica de Firefox.
El fixture registra ahora el stub solo si el host no ofrece esa ruta para GET.
La regresión exige `200` y el cuerpo del endpoint preexistente. Los casos de
módulo esperan la navegación después del `303` antes de inspeccionarla.
La reproducción usa un endpoint de prueba GET/POST con el mismo patrón;
no se ejecutaron los hosts de DEV1/DEV2 ni se mezclaron sus ramas.

`npm ci` de UI y arnés, typecheck y build React correctos. Build .NET Release:
0 errores, 0 avisos. Pruebas independientes sobre la común incorporada:

| Suite Release | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| E2E Chromium | 27 | 21 | 0 | 6 |
| E2E Firefox | 27 | 21 | 0 | 6 |
| Accesibilidad Chromium (repetición dirigida) | 7 | 7 | 0 | 0 |
| Accesibilidad Firefox (repetición dirigida) | 7 | 7 | 0 | 0 |
| Contrato 1.0.0 | 251 | 250 | 0 | 1 |
| Compatibilidad SQLite | 7 | 7 | 0 | 0 |

Cada navegador pasó los tres clientes y la regresión de enrutamiento. Se
habilitaron selector y errores de accesibilidad automatizada 400/403/503.
Se mantuvieron las seis omisiones OAuth sin `G1_OIDC_ORIGIN` y la omisión de
T061 sin `G1_ME_ORIGIN`; no se repitieron aquí sus ejecuciones reales de
`80e6e8b`. La evidencia histórica de ambos permanece en este documento.

### T092: matriz US6 y dependencias

| Criterio | Evidencia actual | Pendiente |
| --- | --- | --- |
| Éxito y error por operación contra esquema | Contrato `1.0.0`: 250 aprobadas. | DEV4: matriz T052 y cobertura de operaciones nuevas cuando estén disponibles. |
| Autorización, PKCE, `/me`, logout y revocación en dos navegadores | Selector y enrutamiento comprobados ahora; OAuth real histórico en `80e6e8b`. | DEV1/DEV2: recorrido `2.0.0` en host integrado, en Chromium por PR y otro navegador programado. |
| CI bloquea incompatibilidades | Lint local v2 válido; control negativo de oasdiff en la evidencia histórica. | DEV1: acreditar el gate y el recorrido integrado en CI. |
| Teclado, axe y lector de pantalla | Automatización del selector y errores en ambos navegadores. | DEV5: NVDA manual de T054 incompleta; T057 y US6 siguen abiertas. |

**Dependencia externa de audiencias:** DEV2 en `475b3fd` publicó 7/12
coincidencias en la matriz HTTP de `/me`: tres audiencias de módulo y una
audiencia incorrecta obtuvieron `200` en vez de `401`, y `g3-service` obtuvo
`401` en vez del `403` esperado. DEV2/DEV4 deben corregir y verificar la
validación de audiencia y tipo de token. Además, `identity.api` para
`g2-web` figura en OpenAPI y falta en la guía del host de composición.
DEV1/DEV2 deben reconciliar ese registro. DEV3 debe proporcionar los tres
contratos de negocio, sus fixtures y asignaciones directas; DEV2 debe
emitir sus claims y DEV4 aplicar las políticas y auditoría correspondientes.

### Opción B: aceptación en Azure

Pendiente del despliegue. Usar cuentas de prueba autorizadas y registrar
revisiones, navegadores, estados HTTP y resultado, sin guardar credenciales
ni parámetros sensibles del callback.

| Caso | Resultado esperado |
| --- | --- |
| Discovery y JWKS desde la red consumidora | `issuer` coincide con `Authority`; se abre el `jwks_uri` anunciado por HTTPS con certificado válido. |
| A inicia sesión y B autoriza en el mismo perfil | Si la sesión de G1 está activa y la política lo permite, B no repite login. Cada cliente conserva su propio callback, PKCE y audiencia; no hay tokens ni cookies compartidos entre aplicaciones. |
| B en perfil limpio | Requiere autenticación; ningún estado local de A se transfiere. |
| CORS y retornos de ambos clientes | El origen HTTPS autorizado funciona; un origen ajeno no recibe permiso CORS. Los retornos no registrados se rechazan. |
| Logout desde A y nueva autorización desde B | El retorno es el registrado para A. B no reutiliza la sesión cerrada en G1; se verifica por separado la vigencia de su sesión local o token previo. |
| Audiencias y almacenamiento | Cada API acepta su audiencia y rechaza la ajena. No hay refresh ni credenciales persistidas en los frontends; callback y telemetría no conservan códigos ni tokens. |

### Quickstart §§10–11 y revisión contractual histórica

- **§10 / US6:** contrato, compatibilidad y selector pasan con los límites de
  la tabla. `IdentityEndpointsTests` valida respuestas HTTP y esquemas de
  `/me`, `/summary` y `/lookup` en un host de pruebas. Los tres exigen sesión:
  `401 identity.session.required` sin credencial y `401 identity.session.invalid`
  cuando la sesión no es válida; `/summary` y `/lookup` devuelven
  `403 identity.permission.denied` sin permiso. Se comprobó `Cache-Control:
  no-store` en las respuestas aplicables. `/me` se verificó además con Bearer
  real en `80e6e8b`; el `404` histórico correspondía a una composición
  anterior. Ese E2E no acredita toda la matriz de permisos de resumen y lote.
- **§11 / SC-006:** Redocly `2.83.0`, 0 errores y 5 avisos existentes
  (dos URLs localhost, dos respuestas `4XX` y una `2XX`); oasdiff `1.41.0`
  no detectó cambios frente a `f7e79bd`, ni rupturas frente a `main`
  (`8c03ee1`). Como control negativo, quitar `/me` de una copia temporal
  produjo `api-path-removed-without-deprecation` (salida 1 con `--fail-on ERR`).
  El escaneo local de patrones del workflow no encontró coincidencias en
  archivos rastreados. El bundle coincide con la copia
  incrustada tras normalizar LF. En Windows, `export-openapi.sh runtime`
  abortó en el `grep` final de CSP; la comprobación HTTP independiente contra
  Kestrel confirmó copia publicada, ETag/304, assets Swagger y CSP esperada.
  La [CI de PR de `3aa9774`][ci] está verde; corresponde al commit publicado,
  no al diff local ni a la ejecución de OAuth, NVDA o rendimiento. Falta
  acreditar SC-005 en cada PR y en otro navegador programado (T056), y NFR-008
  en el entorno de CI exigido. En `80e6e8b`, Redocly mantuvo 0 errores y 5
  avisos, y oasdiff no detectó cambios frente a `f7e79bd`. Los pases reales
  de Chromium y Firefox del 5 de diciembre son ejecuciones locales.
- **Para revisión T058/T063:** confirmar en la [guía](guia-consumo-identidad.md)
  y el [CHANGELOG](CHANGELOG-contrato.md) los códigos y caché anteriores,
  audiencia provisional `identity-api` (D-016), ámbitos por `userId` (D-003),
  contacto propio (D-017), revocación efectiva en G1 frente a expiración del
  JWT fuera de G1 (D-005) y la política de versionado y convivencia (D-014).

## Composición DEV1 y cierre del fallo Firefox (2026-12-11)

DEV1 no publicó una rama conjunta. La comprobación se hizo en un worktree
aislado, detached en `29eca19` (`dev1/host-auth-integration`), con merge sin
commit de `8cddf58` (PR #30, esta rama) y `0ea1569` (PR #17,
`dev2/authentication`). No se modificó ninguna rama de DEV1-DEV4 ni se mezcló
su desarrollo en `dev5/contrato-2.0.0`; los resultados describen esa
reproducción propia y no el entorno de DEV1.

### Fallos reproducidos

| Variante reproducida | Chromium | Firefox |
| --- | --- | --- |
| `ModuleClientSelectorSpecs` con el fixture `GetIdAsync` | 3 fallos de 4 (`400` donde se esperaba `200`) | 3 fallos de 4 (`400` donde se esperaba `200`) |
| `ModuleClientSelectorSpecs` con `ReferenceId` y espera de URL final | 4/4 | 3 fallos de 4 (`TimeoutException`) |
| `TokenStorageSpecs` (`coach.ana`, `303`) con `ReferenceId` y host real | 4/4 | 1 fallo de 4 (`NS_ERROR_NET_ERROR_RESPONSE`) |

En el selector, el `GET` del fixture devolvía `400` donde la prueba esperaba
`200` (línea 77) antes de llegar a `/connect/authorize`. Al fijar
`ReferenceId` en el fixture, el `POST` devolvía `303` y el navegador emitía la
navegación, pero el host real lanzaba
`System.InvalidOperationException: The payload associated with a reference
token cannot be retrieved. This may indicate that the token entry was
corrupted.` desde
`OpenIddict.Server.OpenIddictServerHandlers.Protection.ValidateReferenceTokenIdentifier`.
La prueba anterior esperaba la URL final y terminaba en `TimeoutException`.

**Causa.** No es una diferencia de Firefox ni una `AmbiguousMatchException`
del enrutador. El fixture creaba el request token con el id interno de la
entidad y sin `Payload`; el host real resuelve el `request_uri` solo por
`ReferenceId` y la validación exige un payload no vacío. Fijar `ReferenceId`
corrige la resolución, pero un request token sintético sigue sin payload
válido para el servidor real. Por eso el fixture no debe exigir que el host
OAuth ajeno complete la navegación.

### Cambios en DEV5

- [`SelectorHostFixture`][selector-fixture] crea el request token con
  `ReferenceId` y expone `RequestUriReferencesRequestTokenAsync`. La regresión
  `HostedSelectorRequestUriResolvesByReferenceId` falla con el fixture anterior
  (1/1) y pasa con el nuevo (1/1) en Firefox.
- `MapAuthorizeStubWhenMissing` devuelve si registró el stub y
  `UsesAuthorizeStub` permite distinguir el host aislado del host OAuth real.
  La regresión de ruta preexistente sigue exigiendo que no se registre un
  segundo `GET` cuando ya existe uno.
- [`ModuleClientSelectorSpecs`][module-e2e] acredita que el navegador emite el
  `GET /connect/authorize` con `client_id` y `request_uri`, sin exigir la
  respuesta del host de DEV1/DEV2.
- [`TokenStorageSpecs`][token-e2e] vuelve al origen del fixture tras el `303`
  para inspeccionar `localStorage` y `sessionStorage`. Si el host real rechaza
  el request token sintético, el fallo de navegación no se atribuye al
  selector.

### Evidencia ejecutada

| Ejecución | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| `ModuleClientSelectorSpecs` Chromium (aislado y composición) | 5 | 5 | 0 | 0 |
| `ModuleClientSelectorSpecs` Firefox (aislado y composición) | 5 | 5 | 0 | 0 |
| `TokenStorageSpecs` Chromium (aislado y composición) | 4 | 4 | 0 | 0 |
| `TokenStorageSpecs` Firefox (aislado y composición) | 4 | 4 | 0 | 0 |

La común `6418252` se incorporó con `git merge --no-commit --no-ff`; no hubo
conflictos y `git ls-files -u` quedó vacío, con `MERGE_HEAD` abierto. Sobre
esa fusión local:

| Suite Release | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| Build .NET Release | — | — | 0 | — |
| Build React (typecheck + Vite) | — | correcto | 0 | — |
| E2E Chromium | 28 | 19 | 0 | 9 |
| E2E Firefox | 28 | 19 | 0 | 9 |
| Accesibilidad Chromium (selector y 400/403/503) | 7 | 7 | 0 | 0 |
| Accesibilidad Firefox (selector y 400/403/503) | 7 | 7 | 0 | 0 |
| Contrato 2.0.0 | 279 | 278 | 0 | 1 |
| Compatibilidad SQLite | 8 | 8 | 0 | 0 |

Las nueve omisiones E2E son las seis de OAuth sin `G1_OIDC_ORIGIN` y las tres
de errores de accesibilidad sin `G1_RUN_SELECTOR_ERROR_A11Y`. No se repitieron
las ejecuciones reales de T053/T061 en `80e6e8b` ni se atribuyen al runtime
`2.0.0`.

### Estado de tareas

| Tarea | Estado | Dependencia |
| --- | --- | --- |
| T091 | Guía y clientes públicos cubiertos; selector `g2-web`, `g3-web` y `g4-web` con evidencia en ambos navegadores. | DEV2: registro y runtime `2.0.0`; DEV1: revisión contractual. |
| T092 | Matriz US6/US7 actualizada con el fallo de composición corregido y las suites Release de la fusión. | DEV1/DEV2: composición real y CI; DEV3/DEV4: endpoints, políticas y auditoría. |
| T054 | Automatización 7/7 por navegador; NVDA manual incompleta. | Persona revisora y DEV5. |
| T057 | Regresión Release y recorrido local; sin T052/T056 cerradas. | DEV4: T052; DEV1: CI y Firefox programado. |

La [opción B](#opción-b-aceptación-en-azure) sigue siendo una propuesta
pendiente de despliegue real. No se declara APTA la composición ni el runtime
`2.0.0` con esta evidencia local.

[selector-fixture]: ../../tests/G1.Identity.E2E/SelectorHostFixture.cs
[module-e2e]: ../../tests/G1.Identity.E2E/ModuleClientSelectorSpecs.cs
[token-e2e]: ../../tests/G1.Identity.E2E/TokenStorageSpecs.cs

## Común, registro de clientes y T092 (2026-12-12)

**Estado Git comprobado.** Rama `dev5/contrato-2.0.0`, HEAD
`a5c9a3f1d72783ab9a62c3b38eb37b95ca394589`, merge de `8cddf58` y
`6418252`; `origin/dev5/contrato-2.0.0` apunta al mismo SHA y el árbol
estaba limpio al iniciar. No hay `MERGE_HEAD`. El merge descrito en la
sección anterior se materializó como `a5c9a3f` y se publicó; aquella
sección conserva lo ejecutado antes de ese commit. En esta revisión no se
hizo merge, rebase, reset, cherry-pick, pull ni cambio de rama. La común se
actualizó con `git fetch --no-tags origin 001-g1-identidad-contrato-mock` y
se inspeccionó en lectura, sin incorporarla.

### Delta de la común `6418252` → `6c431d9`

Siete archivos y ninguno de `src/G1.Identity.Mock`, `src/G1.Identity.Mock.Ui`
ni de las suites de pruebas: workflow de CI, `Directory.Packages.props`,
`global.json`, `scripts/check-openapi-2.0.sh`, `docs/g1/validacion-t078.md`,
`tasks.md` y el README E2E. El delta:

- fija oasdiff `1.43.0` con SHA-256 y hace fallar la CI ante errores de
  ejecución o cambios inesperados entre `1.0.0` y `2.0.0` (T078 completada);
- actualiza SDK a `10.0.405` y runtime a `10.0.16`;
- fija `Microsoft.Bcl.Cryptography` `10.0.16` por CVE-2026-128145.

Este entorno tiene SDK `10.0.404` y el `global.json` de esta rama sigue en
`10.0.404`; por eso el delta no se incorporó y los conteos de código de esta
rama no cambian. El gate de T078 refuerza SC-006 en la común, pero no
ejecuta OAuth ni el runtime `2.0.0`, y esta rama todavía no lo incorpora.

### Registro de clientes: 8 pruebas contractuales nuevas

[`ClientRegistryContractTests`][client-registry-tests] valida el
`openapi.v2.yaml` normativo (copiado al directorio de salida por el
`.csproj`, no una copia manual) con **8/8 aprobadas**:

| Prueba | Qué fija |
| --- | --- |
| `WebClientsUsePkceWithoutSecretsOrRefresh` | `g2-web`, `g3-web` y `g4-web` son públicos, PKCE S256, `token_endpoint_auth_method=none`, sin secreto, sin `offline_access` y sin refresh. |
| `EachWebClientDeclaresItsOwnSingleModuleScopeAndAudience` | Cada web declara un único scope de módulo y su `defaultAudience` existe en `x-audiences`, con correspondencia exacta scope/audiencia. |
| `WebClientCallbacksAreExactHttpsUris` | Callback y retorno de logout son URIs HTTPS absolutas, sin comodines, query ni fragmento. |
| `ServiceClientsAreConfidentialBackendsWithSeparateAudiences` | `g3-service` y `g4-service` usan Client Credentials, no son navegador, no tienen redirect ni refresh y declaran audiencias existentes; G3 solo `identity-api` y G4 tres audiencias separadas. |
| `ServicePermissionsBelongToTheirDeclaredAudience` | Cada permiso de servicio apunta a una audiencia declarada y no está vacío. |
| `AudiencesAndScopesAreBijective` | Las cuatro audiencias y sus cuatro scopes no se repiten. |
| `PermissionModelNeverDerivesPermissionsFromRoles` | `rolesGrantPermissions=false`, `rolePermissionsUsedForToken=false`, permisos cruzados prohibidos y permisos de usuario por asignación explícita. |
| `InternalFixtureIsNotAnIntergroupClient` | `cli_mock_spa` queda limitado a `Development/Testing` y fuera de los cinco clientes intergrupales. |

Estas pruebas acreditan **contrato**, no registro ni emisión reales. La
opción B exige que cada aplicación tenga su propio cliente, callback y
audiencia sobre una `Authority` común; el contrato ya describe esa forma,
pero el SSO entre aplicaciones solo se puede aceptar en el despliegue.

### Permisos y selector: comprobación aislada

- `QueryActivePermissionsAsync` consulta solo
  `UserPermissionAssignment` con `RevokedAtUtc == null`; no une roles ni
  `RolePermission`. `MockPersonaAuthentication` construye por separado los
  claims `roles` y `permissions`.
- `MockPersonaAuthenticationResolvesDirectPermissionsOnlyAndReflectsRevocations`
  concede un permiso directo a una persona sin rol, revoca otro y comprueba
  que un rol privilegiado no aporta permisos.
  `UnverifiedEmailPersonaWithPrivilegedRoleDoesNotReceiveSensitivePermissions`
  cubre el mismo límite con correo no verificado.
- El código del selector (`src/G1.Identity.Mock.Ui/src`) no contiene
  `client_secret`, `refresh_token`, `offline_access`, `localStorage` ni
  `sessionStorage`. Las únicas apariciones de `role` son atributos ARIA y el
  campo de presentación de las personas de previsualización; no hay deducción
  de permisos.

### Suites ejecutadas sobre `a5c9a3f` más estos cambios

Build .NET Release: **0 avisos y 0 errores**. No se modificó código de
producción ni los tres ficheros E2E protegidos, así que no se repitieron las
suites E2E ya registradas para `a5c9a3f`.

| Suite Release | Total | Aprobadas | Fallidas | Omitidas |
| --- | ---: | ---: | ---: | ---: |
| Contrato (incluye las 8 nuevas) | 287 | 286 | 0 | 1 |
| Compatibilidad SQLite | 8 | 8 | 0 | 0 |

La única omisión es T061 sin `G1_ME_ORIGIN`; no se convierte en aprobada.
Respecto a las 279 de la sección anterior, el total sube a 287 por las ocho
pruebas de registro de clientes. `git diff --check` no informa errores y el
escaneo del fichero nuevo solo encuentra la aserción que prohíbe
`client_secret` en el contrato.

### T092, T057 y US6

| Criterio US6 | Estado con esta evidencia | Pendiente |
| --- | --- | --- |
| 1. Éxito y error por operación validados contra esquema (T052) | Parcial: 286 aprobadas del contrato `1.0.0`; las nuevas pruebas validan metadatos de la `2.0.0`, no sus operaciones HTTP. | DEV4: matriz de las 19 operaciones; DEV2/DEV3: operaciones nuevas en runtime. |
| 2. Playwright en Chromium y otro navegador | Cumplido en local para selector y T053 histórica. | DEV1: ejecución programada de CI (T056) y host definitivo. |
| 3. La CI falla ante un cambio incompatible | La común acredita T078 con oasdiff fijado. | DEV1: incorporar ese gate a esta rama y acreditar el recorrido; no se declara en `a5c9a3f`. |
| 4. Selector con teclado y lector de pantalla | Automatizado 7/7 por navegador; NVDA del 400 parcial. | DEV5 y persona revisora: T054 manual completa. |

T092 queda **preparada y con evidencia adicional**, no completada: faltan el
runtime `2.0.0`, los endpoints intergrupales, la matriz T052, la CI
integrada y la aceptación manual. T057 sigue abierta por T052, T056 y T054.
US6 y US7 no se declaran completadas.

### Opción B: qué queda preparado y qué exige Azure

| Caso de la matriz | Cobertura actual | Datos reales necesarios |
| --- | --- | --- |
| Discovery y JWKS desde la red consumidora | Contrato con `issuer` y `jwks_uri`; sin comprobación de red. | URL HTTPS de G1, certificado válido y salida de red de cada módulo. |
| A inicia sesión y B autoriza en el mismo perfil | El contrato separa clientes, callbacks y audiencias. | Registro real de `g2-web`/`g3-web`/`g4-web`, política de sesión y cookie de G1, cuentas de prueba autorizadas. |
| B en perfil limpio | Sin estado compartido en el contrato. | Navegador y perfil limpios por caso. |
| CORS y retornos de ambos clientes | Callbacks HTTPS exactos, sin comodines. | Orígenes y callbacks registrados por aplicación; comprobación de un origen ajeno. |
| Logout desde A y nueva autorización desde B | Retornos de logout exactos por cliente. | URIs de logout registradas y política de sesión real; verificar la sesión local o token previo de B. |
| Audiencias y almacenamiento | Una audiencia por token web, sin secreto ni refresh, almacenamiento del selector vacío. | Registrar estados HTTP y resultado, sin guardar credenciales, códigos ni parámetros sensibles. |

No se inventan URLs, clientes ni despliegues. La opción B sigue siendo una
propuesta pendiente de aceptación real; esta rama solo aporta la comprobación
contractual de su forma.

### Defectos y responsables

| Hallazgo | Responsable |
| --- | --- |
| `identity.api` para `g2-web` figura en OpenAPI y la guía de composición lo excluye. | DEV1/DEV2: alinear registro y contrato. |
| La matriz HTTP de `/me` de DEV2 dio 7/12 coincidencias de audiencia. | DEV2/DEV4: corregir y verificar. |
| La matriz de las 19 operaciones (T052) sigue pendiente. | DEV4. |
| No hay runtime `2.0.0` ni endpoints intergrupales publicados. | DEV1/DEV2/DEV3/DEV4. |
| T054 NVDA manual incompleta y T056 de CI sin acreditar. | DEV5/persona revisora y DEV1. |
| El `global.json` de la común exige SDK `10.0.405`; este entorno tiene `10.0.404`. | DEV1 o instalación local antes de incorporar la común. |

[client-registry-tests]: ../../tests/G1.Identity.ContractTests/ClientRegistryContractTests.cs

## Propuesta para DEV1 (sin editar los archivos)

- `docs/g1/validacion-fase-a.md`, §6: añadir la evidencia del 2026-12-05
  de `80e6e8b`. Registrar `/me` con Bearer real y el p95 local de 7,259 ms
  (100 muestras), con resumen y lote verificados por contrato dentro de su
  alcance. Conservar §8 como histórico y añadir en §9 «400/403/503: 3/3
  automatizadas por navegador; NVDA parcial para 400».
- `tests/G1.Identity.ContractTests/README.md`, sección T061: sustituir
  la indicación de `404` como omisión por «sin
  `G1_ME_ORIGIN`, omitida; con origen configurado y `404`, fallida».
- `specs/001-g1-identidad-contrato-mock/tasks.md`: proponer `[x]` para
  T004/T062/T070/T072; T029 tras confirmar la revisión visual o si DEV1 acepta
  la evidencia técnica como suficiente. Mantener T053/T054/T057/T061
  abiertas; registrar la evidencia temporal de T053/T061 sin marcarlas como
  aceptadas. T058/T063 pendientes de revisión y T058 también de SC-001.
- `.github/workflows/ci-g1-identity.yml`: conservar el orden React → .NET
  validado en el host temporal con los cambios de T030 de la PR #25.
  Confirmar el recorrido OAuth integrado en Chromium por PR y en Firefox
  en ejecución programada.

## Texto propuesto para la PR #11

> **Alcance.** Selector de personas React/TypeScript con diseño La Safor,
> foco visible, catálogo `.resx` y POST nativo. Añade cobertura Chromium de
> accesibilidad y almacenamiento, seis casos OAuth opt-in (incluido `/me`
> con Bearer y logout de API), prueba de sustitución de proveedor y guía y
> CHANGELOG del contrato 1.0.0.
>
> **Pruebas locales del host temporal `80e6e8b`.** Build Release correcto.
> Solución sin OAuth configurado: 358 detectadas, 351 aprobadas, 0 fallidas
> y 7 omitidas. En ejecuciones separadas con el host real, T053 pasó 6/6 en
> Chromium y Firefox; T061 pasó con p95 de 7,259 ms y 100 muestras.
> Los errores 400/403/503 pasaron axe 3/3 por navegador. Evidencia:
> `docs/g1/validacion-dev5.md`.
>
> **Pendientes de aceptación.** T053/T061 tienen evidencia en el host
> temporal; queda la validación en la rama común definitiva y la aceptación
> formal. T054 requiere completar NVDA; T057 requiere evidencia de T052/T056.
> DEV1 revisa T058/T063, confirma visualmente La Safor y coordina CI y fusión.
> El acuerdo G1 v1.1 y el contrato técnico 2.0.0 quedan pendientes de
> ratificación.
>
> **Archivos ya incluidos que requieren aprobación DEV1:**
> `.github/workflows/ci-g1-identity.yml`, `docs/g1/validacion-fase-a.md` y
> `tests/G1.Identity.ContractTests/README.md`. La PR publicada incluye
> también `SelectorHostFixture.cs`, `SelectorBrowserFixture.cs` y
> `SelectorMessageSpecs.cs`; el diff de cierre no los modifica.

El texto anterior reemplaza los conteos de 6 E2E y 24 pruebas seleccionadas
y la referencia a un endpoint de personas aún por implementar. No presupone
que la CI publicada valide el recorrido integrado.

## Validación manual NVDA — 2026-12-15

**Estado Git al documentar.** Rama `dev5/contrato-2.0.0`, HEAD
`f790b19e51d446acdfe9b7d8b3fa0bdd753a2aca`, árbol limpio al iniciar esta
actualización documental. Las pruebas manuales se ejecutaron contra la
integración G1 `0c65e5461c5385018dae886cf519985fb7f54e96`. Esta sección
registra únicamente la aceptación manual NVDA de T054; las secciones anteriores
conservan su estado y las evidencias históricas de T053, T061, T091 y T092.

### Entorno y método

- Windows 11, Google Chrome y NVDA como lector de pantalla. La versión de NVDA
  no se registró y no se afirma ninguna versión concreta.
- Host G1 integrado en `0c65e54`, con personas y datos ficticios del mock; no se
  usaron datos personales reales.
- **400:** comprobación manual sobre el host integrado; la usuaria vio HTTP 400
  en Chrome Network.
- **Selector válido, 403 y 503:** sesión manual con el arnés temporal
  `%LOCALAPPDATA%\Temp\opencode\g1-nvda-t054`, fuera del repositorio y de los
  worktrees. El arnés reutilizó
  [`SelectorHostFixture`](../../tests/G1.Identity.E2E/SelectorHostFixture.cs) y
  `PrepareSelectionAsync` para preparar solicitudes y cookies de flujo reales,
  la persona bloqueada `user.locked` para el 403 y el escenario de publicación
  ausente de
  [`AccessibilitySpecs`](../../tests/G1.Identity.E2E/AccessibilitySpecs.cs) para
  el 503. No duplicó la autorización, no generó tokens manualmente, no modificó
  archivos versionados y no alteró el host G1 de `5180/7180`.
- No se guardaron capturas, grabaciones, logs ni transcripciones de NVDA. Este
  registro transcribe los resultados confirmados por la usuaria; no atribuye a
  la revisión manual comprobaciones que no constan.

### Escenarios y resultados manuales

| Escenario | Preparación y pantalla | Observación confirmada por la usuaria | Resultado manual | Límite de la evidencia |
| --- | --- | --- | --- | --- |
| Error HTTP 400 | Host integrado; pantalla «No se pudo continuar con el acceso». | Chrome Network mostró HTTP 400. NVDA anunció correctamente el H1 y leyó íntegramente el mensaje y las instrucciones de recuperación. | **Aprobado.** | No consta versión de NVDA ni recorrido exhaustivo de foco. |
| Selector válido (HTTP 200) | Pantalla «Selector de personas de prueba». | NVDA reconoció el H1, la etiqueta «Persona de prueba», el carácter obligatorio y el cuadro combinado; con `Tab` llegó al botón «Continuar» y lo reconoció. | **Aprobado en los elementos comprobados.** | No se afirma que se recorriera todo el formulario ni que se validaran todos los estados de foco u opciones. |
| Error HTTP 403 | Arnés con `SelectorHostFixture` y la persona bloqueada `user.locked`; pantalla «No se pudo seleccionar la persona». | NVDA reconoció el H1 y leyó el mensaje completo con las instrucciones de recuperación. | **Aprobado en lectura y navegación.** | El arnés E2E espera HTTP 403; no consta comprobación manual independiente de Network para este caso. |
| Error HTTP 503 | Arnés con el build del selector no publicado, reutilizando el escenario de `AccessibilitySpecs`; pantalla «El selector no está disponible temporalmente». | La usuaria confirmó visualmente el mensaje; NVDA reconoció el H1 y leyó íntegramente «Vuelve a intentarlo en unos minutos. Si el problema continúa, contacta con soporte». | **Aprobado en lectura.** | El arnés E2E espera HTTP 503; no consta comprobación manual independiente de Network para este caso. |

### Relación con las pruebas automatizadas previas

`AccessibilitySpecs` obtuvo **7/7 aprobadas en Chromium y en Firefox** con
`G1_RUN_SELECTOR_ERROR_A11Y=1` sobre la integración `0c65e54` (worktree de
validación; sin cambios en `tests/G1.Identity.E2E`). La suite cubre axe-core y
contraste, selección solo con teclado y foco visible en escritorio y móvil,
estados de carga/error/vacío/recuperación del selector y los documentos reales
400/403/503, con aserciones de estado HTTP, cabeceras, H1 y texto de
recuperación; el caso 403 recorre la selección de `user.locked` con teclado.

La automatización acredita SC-008 y las comprobaciones de teclado, foco
visible, etiquetas, contraste y errores de NFR-005. La revisión manual NVDA
aporta la lectura con lector de pantalla de US6.4/NFR-005 en los cuatro
escenarios principales y no sustituye axe, las aserciones HTTP ni la
verificación automática. Las cifras y evidencias de T053, T061, T091 y T092 no
se modifican.

### Criterios de T054, SC-008 y NFR-005

| Criterio oficial | Evidencia | Estado |
| --- | --- | --- |
| T054: `AccessibilitySpecs.cs` con axe-core sobre `PersonaSelector.tsx` y páginas de error; navegación solo con teclado | [`AccessibilitySpecs`](../../tests/G1.Identity.E2E/AccessibilitySpecs.cs); 7/7 en Chromium y Firefox con `G1_RUN_SELECTOR_ERROR_A11Y=1` | **Cubierto.** |
| SC-008: el selector pasa las comprobaciones automáticas de accesibilidad y se usa solo con teclado | Automatización 7/7 anterior (axe/contraste, teclado y foco) | **Cubierto.** |
| NFR-005 teclado | Selección completa solo con teclado en escritorio/móvil (Enter y Space) y Tab hasta «Continuar» confirmado con NVDA | **Cubierto** (manual en los elementos comprobados). |
| NFR-005 foco visible | Comprobación automática de orden de foco y contorno `:focus-visible`; no consta recorrido manual exhaustivo de todos los estados de foco | **Cubierto por automatización**; manual parcial. |
| NFR-005 etiquetas | axe y NVDA: H1, etiqueta «Persona de prueba», obligatoriedad y cuadro combinado | **Cubierto**. |
| NFR-005 contraste | axe-core con `color-contrast` superado en selector y errores 400/403/503 en ambos navegadores | **Cubierto por automatización**. |
| NFR-005 errores comprensibles | NVDA leyó H1 y mensaje completo de 400, 403 y 503; la automatización verifica H1, texto de recuperación, cabeceras y estado HTTP | **Cubierto**. |
| US6.4: selector probado solo con teclado y con lector de pantalla básico | Teclado automatizado más revisión manual NVDA de selector y errores 400/403/503 | **Cubierto en el alcance documentado**. |

**Resultado: APTO PARA CIERRE de T054 en el alcance local de la integración
`0c65e54`.** Los requisitos literales de T054 y su entregable (SC-008 y
NFR-005) quedan cubiertos por la automatización 7/7 por navegador y por la
revisión manual NVDA del 2026-12-15 en 400, selector, 403 y 503. No se declara
cubierto por la revisión manual todo el formulario, todos los estados de foco
ni una comprobación manual de Network en 403/503; esas limitaciones no dejan un
criterio oficial de T054 sin evidencia porque la automatización cubre teclado,
foco, contraste y aserciones HTTP. Se propone marcar T054 como completada en
`specs/001-g1-identidad-contrato-mock/tasks.md` (no se modifica en esta
actualización). Este cierre no cierra US6, T057, T092 ni el runtime `2.0.0`:
siguen pendientes T052, T056/CI, endpoints intergrupales y sus demás
responsables.

[ci]: https://github.com/adrianpascualdev/DCU/actions/runs/47185733370
[nvda]: ../../tests/G1.Identity.E2E/README.md#lectura-manual-con-nvda-windows
[host-integrado]: https://github.com/adrianpascualdev/DCU/commit/80e6e8b8472c9d78ca48c1dd28b96241222dd8d3
[muestras-t061]: evidencias-dev5/t061-80e6e8b-muestras.csv

## Cierre final DEV5 — validación sobre la común y cierre T092 (2026-12-21)

Verificación final ejecutada sobre la rama `dev1/cierre-final-g1-2.0.0`
basada en `b0f663ecee1100baa4a022a135521078cec5f6dc` (PR #42 fusionada; `main`
sin cambios en `dac8e40c32b6fc911cd527c85f20b06ba0ccf63f`). El detalle completo
está en [`cierre-final-g1-2.0.0.md`](./cierre-final-g1-2.0.0.md).

| Evidencia final | Resultado |
| --- | --- |
| `src/G1.Identity.Mock.Ui`: `npm ci`, `npm run typecheck`, `npm run build` | **Correcto** (React 19, TypeScript estricto, Vite) |
| E2E Chromium con `G1_RUN_SELECTOR_E2E=1`, `G1_RUN_SELECTOR_ERROR_A11Y=1` | **28 total, 22 correctas, 6 omitidas OAuth, 0 fallidas** |
| E2E Firefox con las mismas variables | **28 total, 22 correctas, 6 omitidas OAuth, 0 fallidas** |
| `AuthorizationFlowSpecs` OAuth en Chromium (seis escenarios, host/callback HTTPS) | **6/6 correctas, 0 fallidas, 0 omitidas** |
| `AuthorizationFlowSpecs` OAuth en Firefox | **6/6 correctas, 0 fallidas, 0 omitidas** |
| `PerformanceTests` T061 con host real y Bearer | **1/1**, p95 **3.652 ms** (`n=100`, calentamiento 5) |
| `AccessibilitySpecs` + selector (documentos 400/403/503, teclado, axe) | **7/7 en Chromium y 7/7 en Firefox**; NVDA consolidado en [`evidencias/t054-nvda.md`](./evidencias/t054-nvda.md) |
| `ModuleClientSelectorSpecs` | **3/3 por navegador** con `g2-web`, `g3-web` y `g4-web`, sin refresh ni secretos |
| `TokenStorageSpecs` y `SelectorMessageSpecs` | Incluidos en las suites verdes; almacenamiento web vacío y catálogo `.resx` en castellano |
| T052 / SC-002 | Matriz de **23/23** operaciones con éxito y error contra esquema en [`tests/G1.Identity.ContractTests/README.md`](../../tests/G1.Identity.ContractTests/README.md) |
| T057 | Quickstart §§5, 7, 8, 9 y 17 ejecutado en entorno controlado con resultados OK en [`validacion-fase-a.md`](./validacion-fase-a.md#11-cierre-final-g1-20-2026-12-21) |
| CI de PR/push | El workflow ejecuta Chromium con el arnés OAuth; T056 sigue abierta por falta de run programado en `main` |

### Aceptación US6 y US7 (T092)

- **US6**: los escenarios 1–4 quedan cubiertos en el alcance local: cobertura
  de las 23 operaciones (T052), flujo Playwright en Chromium y Firefox
  (6/6 por navegador), detección de incompatibilidades con Redocly/oasdiff y
  accesibilidad del selector con teclado/axe/NVDA.
- **US7**: contrato 2.0.0, cinco clientes, permisos explícitos, los tres
  endpoints intergrupales, rechazo cruzado de audiencia/permiso y auditoría
  quedan cubiertos por ContractTests, T083 **34/34** y la validación
  controlada de la sección 17 del quickstart.
- **Límite**: la ejecución programada en `main` (T056) y la aceptación
  externa de consumidores G2/G3/G4/Azure no se acreditan localmente; no se
  declaran cerradas por inferencia.
