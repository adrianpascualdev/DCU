# Validación de cierre DEV5 — fase A

**2026-12-03 · `dev5/ui-e2e` · HEAD `3aa9774` más el diff local de cierre.**
Referencias remotas consultadas: PR [#11](https://github.com/adrianpascualdev/DCU/pull/11)
(Draft, HEAD `3aa9774`), rama común `f7e79bd`, DEV2 `774c0f4` y rama del
contrato técnico `2.0.0` en `fce3bf4`. El contrato de esta rama es **`1.0.0`**;
el acuerdo G1 v1.1 y el contrato técnico `2.0.0` siguen pendientes de
ratificación. D-001 y D-016 siguen abiertas.

## Regresión Release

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
- **Pendientes de host:** host HTTPS local que sirva el build y las personas,
  proveedor OIDC de desarrollo con `cli_mock_spa`, callback HTTPS registrado,
  PKCE S256 y sesión G1 compartida con la API que valide el Bearer y monte
  `/me` y el logout. Para T061: `G1_ME_ORIGIN`, `G1_ME_ACCESS_TOKEN` efímero
  de una persona ficticia y `G1_ME_USER_ID`. La medición exige 5
  calentamientos, 100 respuestas completas y p95 <200 ms. Un `404` con el
  entorno configurado falla; no hay muestras en ese caso.
- **Manual:** NVDA previo del selector fue exploratorio. Queda por registrar
  la lectura NVDA de 400/403/503 según el [procedimiento E2E][nvda] y por
  confirmar visualmente La Safor. El resultado axe/teclado no sustituye esa
  aceptación manual.

## Criterios de cierre

| Tarea | Hecho y verificado | Pendiente o bloqueo | Responsable |
| --- | --- | --- | --- |
| T004 | React 19, TypeScript estricto, Vite, `npm ci`, typecheck y build. | Proponer cierre técnico; registro formal en `tasks.md`. | DEV5 / DEV1 |
| T029 | Selector La Safor, foco visible, teclado y axe; sin almacenamiento de tokens. | Proponer cierre técnico del selector; confirmación visual de DEV1. Publicación de host es T030. | DEV5 / DEV1 |
| T053 | Cinco casos, incluido Bearer sin cookies, 401 sin credencial, 200 con identidad/sesión y `no-store`, logout 204, 401 con el mismo token y almacenamiento vacío. | Abierta: ejecución real de los cinco en la composición actual y SC-005 en CI. Los cuatro pases del entorno temporal son históricos. | DEV5 / DEV2 / DEV1 |
| T054 | Selector y errores 400/403/503 pasan axe, contraste y comprobaciones de teclado/foco aplicables. Preparada lectura del HTML real con NVDA. | Abierta: ejecutar y registrar NVDA de los tres errores. | DEV5 / persona revisora |
| T057 | Regresión y verificación local de §§10–11 registradas abajo. | Abierta: recorrido integrado, cobertura de las 19 operaciones (T052), evidencia de CI de T056 y aceptación de T054. | DEV5 / DEV1 / DEV4 |
| T058 | Guía revisada: generación de cliente, PKCE, D-003/D-016/D-017 y revocación. | Revisión contractual DEV1; SC-001 requiere un consumidor G2/G3/G4 con `/me` 200 en ≤15 min. | DEV5 / DEV1 / consumidor |
| T061 | Prueba del p95 preparada y `404` configurado tratado como fallo. | Abierta: host integrado, Bearer recién emitido y medición SC-007. | DEV5 / DEV2 / DEV1 |
| T062 | Textos de interfaz en castellano, identificadores en inglés; recursos `.resx` de UI y host, catálogo UI verificado en Chromium. | Proponer cierre técnico; registro formal. | DEV5 / DEV1 |
| T063 | CHANGELOG `1.0.0`, decisiones provisionales y política de incompatibilidades revisados. | Aprobación de exactitud contractual. | DEV5 / DEV1 |
| T070 | Cuatro pruebas de selector aislado/alojado verifican ausencia de almacenamiento web, cookies propias y canje desde el navegador. | Proponer cierre técnico del selector; canje real actual pendiente en T053. D-001 abierta. | DEV5 / DEV1 |
| T072 | Mismo consumidor acepta ambos proveedores y rechaza la confianza anterior cambiando emisor, cliente y claves en transporte controlado. | Proponer cierre técnico de la prueba; aceptación con consumidores reales aparte. D-016 abierta. | DEV5 / DEV1 |

### Quickstart §§10–11 y revisión contractual

- **§10 / US6:** contrato, compatibilidad y selector pasan con los límites de
  la tabla. `IdentityEndpointsTests` valida respuestas HTTP y esquemas de
  `/me`, `/summary` y `/lookup` en un host de pruebas. Los tres exigen sesión:
  `401 identity.session.required` sin credencial y `401 identity.session.invalid`
  cuando la sesión no es válida; `/summary` y `/lookup` devuelven
  `403 identity.permission.denied` sin permiso. Se comprobó `Cache-Control:
  no-store` en las respuestas aplicables. Falta repetir con Bearer emitido
  por el proveedor integrado; el `404` histórico pertenecía al host temporal.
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
  en el entorno de CI exigido.
- **Para revisión T058/T063:** confirmar en la [guía](guia-consumo-identidad.md)
  y el [CHANGELOG](CHANGELOG-contrato.md) los códigos y caché anteriores,
  audiencia provisional `identity-api` (D-016), ámbitos por `userId` (D-003),
  contacto propio (D-017), revocación efectiva en G1 frente a expiración del
  JWT fuera de G1 (D-005) y la política de versionado y convivencia (D-014).

## Propuesta para DEV1 (sin editar los archivos)

- `docs/g1/validacion-fase-a.md`, §6: añadir una entrada 2026-12-03 con la
  tabla Release y los resultados de §11 anteriores; actualizar
  `getCurrentIdentity`, `getUserSummary` y `lookupUsers` a «implementadas y
  verificadas por contrato; integración con Bearer pendiente». Conservar
  §8 como histórico y añadir en §9 «400/403/503: 3/3 automatizadas;
  lectura NVDA pendiente». Para T061 anotar «0 muestras; sin p95; un
  404 configurado falla».
- `tests/G1.Identity.ContractTests/README.md`, sección T061: sustituir
  la indicación de `404` como omisión por «sin
  `G1_ME_ORIGIN`, omitida; con origen configurado y `404`, fallida».
- `specs/001-g1-identidad-contrato-mock/tasks.md`: proponer `[x]` para
  T004/T062/T070/T072; T029 tras confirmar la revisión visual o si DEV1 acepta
  la evidencia técnica como suficiente. Mantener T053/T054/T057/T061
  abiertas; T058/T063 pendientes de revisión y T058 también de SC-001.
- `.github/workflows/ci-g1-identity.yml`: revisar el orden T030/T056.
  Actualmente la solución se compila antes de crear `dist`; el arnés de
  Chromium usa el `dist` generado después, pero el target MSBuild de
  publicación del selector no lo puede copiar en ese primer build limpio.
  Confirmar el orden de empaquetado y la ejecución del recorrido integrado
  en Chromium por PR y en otro navegador en ejecución programada.

## Texto propuesto para la PR #11

> **Alcance.** Selector de personas React/TypeScript con diseño La Safor,
> foco visible, catálogo `.resx` y POST nativo. Añade cobertura Chromium de
> accesibilidad y almacenamiento, cinco flujos OAuth opt-in (incluido `/me`
> con Bearer y logout de API), prueba de sustitución de proveedor y guía y
> CHANGELOG del contrato 1.0.0.
>
> **Pruebas locales.** `npm ci`, typecheck, build React, restore y build
> Release correctos. Solución: 250 detectadas, 244 aprobadas, 0 fallidas y
> 6 omitidas. Chromium: 17/22 aprobadas; 400/403/503 pasan axe (3/3).
> Contrato: 220/221; SQLite: 7/7. Cinco casos OAuth y T061 omitidos por falta
> de entorno integrado. Redocly sin errores y oasdiff sin cambios frente a
> la rama común revisada. Evidencia: `docs/g1/validacion-dev5.md`.
>
> **Pendientes de aceptación.** T053/T061 necesitan el proveedor de DEV2 y el
> host integrado que valide el Bearer y comparta sesión; T054 requiere
> lectura NVDA de 400/403/503; T057 requiere completar T052/T056 y la
> validación integrada. DEV1 revisa T058/T063, confirma visualmente La Safor
> y coordina T030, CI y fusión. El listado de personas ya existe; falta el
> registro en el host integrado. El acuerdo G1 v1.1 y el contrato técnico
> 2.0.0 quedan pendientes de ratificación.
>
> **Archivos ya incluidos que requieren aprobación DEV1:**
> `.github/workflows/ci-g1-identity.yml`, `docs/g1/validacion-fase-a.md` y
> `tests/G1.Identity.ContractTests/README.md`. La PR publicada incluye
> también `SelectorHostFixture.cs`, `SelectorBrowserFixture.cs` y
> `SelectorMessageSpecs.cs`; el diff de cierre no los modifica.

El texto anterior reemplaza los conteos de 6 E2E y 24 pruebas seleccionadas
y la referencia a un endpoint de personas aún por implementar. No presupone
que la CI publicada valide el recorrido integrado.

[ci]: https://github.com/adrianpascualdev/DCU/actions/runs/47185733370
[nvda]: ../../tests/G1.Identity.E2E/README.md#lectura-manual-con-nvda-windows
