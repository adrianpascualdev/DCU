# Propuestas DEV1 posteriores a PR #12 (solo propuestas)

Estado: **propuestas documentales; direcciones acordadas no contractuales**. Las
secciones que indican «dirección acordada» registran decisiones de producto, no
validación técnica ni aprobación contractual. Este documento no implementa T049,
no modifica el contrato OpenAPI v1, no marca T030/T056/T064/T065 como completadas
y no cierra ninguna decisión pendiente (D-001, D-012, D-016).

## 1. T049 — casos de token preparados para el mock (FR-035 / FR-036)

Responsable de la implementación: DEV2. **T049 sigue `[ ]`** en `tasks.md`.
No se implementa aquí.

### Dirección acordada pendiente de validación técnica por DEV2

Se aprueba la dirección arquitectónica con parámetro de extensión mock
**`mock_token_scenario`** en `POST /connect/token`, **únicamente durante el canje
`grant_type=authorization_code` con PKCE S256**. No se añade un parámetro nuevo a
`/connect/authorize`, no se acepta en `refresh_token` ni en otros grants y no se
crea una vía de emisión alternativa a `/connect/token`.

Valores permitidos, exactamente:

- `token.expired`
- `token.revoked`
- `token.wrong-audience`
- `token.invalid-signature`

Restricciones:

- **Sin `mock_token_scenario`: comportamiento OAuth normal**, sin activar ningún
  escenario implícitamente ni persistirlo para peticiones posteriores.
- **Solo `Development`/`Testing`.** Cualquier uso del parámetro fuera de esos
  entornos se **rechaza explícitamente**; no se ignora silenciosamente.
- **Solo clientes de prueba autorizados.** Un cliente no autorizado que envía el
  parámetro se **rechaza explícitamente**; `client_id`, autenticación de cliente,
  PKCE S256 y todas las validaciones OAuth normales siguen aplicando.
- **Valor desconocido:** rechazo explícito; no hay fallback a token normal ni
  fallback a otro escenario. Se usan errores OAuth ya aplicables y **no se añaden
  códigos de error públicos nuevos**. El nombre del parámetro no es ningún
  `ProblemDetails.code`, `OAuth error`, `scope` ni permiso.
- **No asumir revocación externa inmediata.** `token.revoked` registra el token
  como revocado en el almacén de OpenIddict/G1, pero un JWT autocontenido ya
  entregado no se invalida mágicamente en consumidores externos. Sin introspección
  ni canal de revocación soportado, esos consumidores solo garantizan rechazo por
  G1 en su siguiente validación o cuando expire el TTL del access token. No se
  altera SC-010 ni se promete revocación inmediata en G2/G3/G4.
- **No confundir clave desconocida con firma inválida.** `token.invalid-signature`
  significa token bien formado cuya firma **no valida criptográficamente** con la
  clave pública aplicable; usa una clave de prueba no publicada en `/jwks.json`.
  Un `kid`/clave desconocida es otro fallo de resolución de clave, no sinónimo de
  `token.invalid-signature`; no se crea código público adicional. `token.wrong-audience`
  conserva firma válida pero `aud` incompatible con el consumidor/identity API.
- **T049 no está aprobado contractualmente ni implementado.** DEV2 debe validar
  nombres, errores, reset, orden con claims/sesión y persistencia sin cambiar OAuth
  normal ni exponer claves privadas/tokens.

### Objetivo

Disponer de cuatro casos reproducibles sin crear una vía de emisión alternativa.

### Diseño propuesto

1. `Fixtures/EdgeCaseTokens.cs` expone un catálogo **de descriptores**, nunca tokens
   prefabricados ni claves privadas. Cada descriptor indica el caso, la persona
   ficticia (`sub`/`sid`) y la mutación aplicable al JWT que emite OpenIddict.
2. La selección controlada por el cliente de prueba es exclusivamente el form
   `mock_token_scenario=<valor permitido>` en el canje `authorization_code`+PKCE;
   validar lista blanca, entorno y autorización del cliente. No usar `scope` como
   sustituto ni un claim libre no validado.
3. La mutación se aplica **dentro del handler de `/connect/token`**: sigue siendo
   OpenIddict quien firma y emite, con `iss`, `jti` y metadatos coherentes. No se
   construyen JWT en otro endpoint ni se escriben tokens en el código fuente.
   - `token.expired`: `exp` anterior a `now` respetando la tolerancia de 2 min.
   - `token.revoked`: JWT bien formado cuyo `jti` se marca como revocado en el
     almacén de OpenIddict tras la emisión; no implica revocación inmediata en
     consumidores externos.
   - `token.wrong-audience`: `aud` distinto de la audiencia esperada (provisional
     `identity-api` según contrato), sin tocar el ID token.
   - `token.invalid-signature`: firma criptográficamente inválida, distinta de
     `kid` desconocido; clave de prueba no publicada en `/jwks.json`, clave privada
     no expuesta.
4. `/api/v1/identity/mock/reset` restaura el catálogo y las revocaciones.

### Reproducibilidad y separación de datos

- Cada caso usa una persona ficticia distinta, con `sub`/`sid` propietario G1 y sin
  datos de contacto de G2/G3/G4 (D-017).
- La ejecución se documenta en `quickstart.md` con una secuencia de `curl`:
  autorización PKCE → canje en `/connect/token` → llamada a `/api/v1/identity/me`
  → reset. No depende del orden de las pruebas ni de estado compartido.
- El reinicio del proceso y `mock/reset` deben dar el mismo resultado.

### Errores y pruebas

- Los cuatro valores `token.*` son **nombres de escenario de entrada**, no códigos
  de error públicos. `/api/v1/identity/me` sigue usando `application/problem+json`
  y los códigos ya contractuales, sin detalles internos, tokens ni identificadores
  de usuario innecesarios; OAuth usa `invalid_grant`/`invalid_token`/`invalid_request`
  según el caso existente, sin `error_description` sensible. **No se añaden códigos
  de error públicos no aprobados.**
- Pruebas de contrato exigidas a DEV2: los cuatro casos; sin parámetro normal;
  rechazo explícito en `Production`; rechazo explícito fuera de Development/Testing;
  rechazo para cliente no autorizado; rechazo de valor desconocido; restricción al
  canje `authorization_code`+PKCE S256; no emisión fuera de `/connect/token`;
  no revocación externa inmediata; `kid` desconocido distinto de firma inválida;
  no aparición de clave privada en JWKS; e `iss`/`jti`/metadatos coherentes;
  reinicio y `mock/reset` deterministas e idempotentes.

### Impacto contractual

**`mock_token_scenario`, sus cuatro valores, restricciones y errores NO se añaden
todavía a `openapi.v1.yaml`.** Dirección acordada para mock en Development/Testing,
pendiente de validación técnica por DEV2; no contrato público. Cualquier añadido
contractual futuro requeriría aprobación explícita del dueño del contrato.
D-016 permanece abierta: `identity-api` sigue siendo provisional.

## 2. Logout OIDC sin `id_token_hint` y sin afectar a sesiones ajenas

Responsables: DEV2 (`/connect/logout`) y DEV4 (sesiones/auditoría).
**Dirección acordada, no implementada.**

### Problema

`id_token_hint` es opcional en el contrato (FR-024), pero un navegador que solo
tiene la cookie de sesión del proveedor necesita cerrar **su propia** sesión OIDC
sin aportar un ID token y sin revocar la de otros usuarios.

### Diseño propuesto

**Decisión acordada:** mantener el contrato actual y `id_token_hint` opcional, y
asociar de forma segura la cookie con la sesión OIDC concreta. No se infiere la
sesión de un `client_id` suelto. Si cookie e `id_token_hint` identifican sesiones
distintas, **fallar cerrado sin revocar nada**. Usar las validaciones nativas del
framework de autenticación y **protección CSRF** en POST `/connect/logout`.
**No se implementan tareas ajenas ni se cambia OpenAPI.**

1. `/connect/logout` resuelve la sesión en este orden, sin inferirla de un
   `client_id` suelto:
   1. cookie de autenticación del proveedor (`__Host-g1.session`): usar validación
      nativa del framework; validar firma, `exp`, `__Host`, `Secure`, `HttpOnly`,
      `SameSite`, estado de sesión y no revocación; obtener `sid` y `sub` del
      principal y resolver esa sesión OIDC concreta, no una sesión global.
   2. `id_token_hint`: validar `iss`, `aud`, `exp` y `sid`. Si ambas fuentes están
      presentes y el `sid` difiere, **fallar cerrado** sin revocar nada.
   3. Si no hay ninguna fuente válida, no revocar ninguna sesión; responder según
      el contrato sin redireccionar a una URI no validada.
2. La revocación se limita a la autorización, los refresh tokens y la sesión
   asociados a ese `sid`. Nunca se usa un ámbito global de usuario ni se divulga
   el número de sesiones ajenas. `DELETE /sessions/{sessionId}` sigue devolviendo
   `404` para sesiones ajenas o inexistentes (FR-019).
3. `post_logout_redirect_uri` se comprueba por **coincidencia exacta** con las URI
   registradas para el `client_id` resuelto desde la sesión/hint; se rechazan
   comodines yURI no registradas. `state` se devuelve sin modificar.
4. Auditoría: evento `logout` con `correlationId`, `sessionId` opaco, resultado y
   marca temporal; sin tokens, correos ni nombres (FR-023, FR-044).
5. `id_token_hint` se mantiene como mecanismo estándar para clientes que no usan
   cookie del proveedor. Esta propuesta **no decide D-001**: admite BFF y SPA.

### Impacto contractual

No cambia el esquema: el contrato ya declara `id_token_hint` como opcional. Solo
se añadiría una nota de consumo (guía de DEV5) sobre el orden de resolución y el
comportamiento sin credenciales de sesión.

## 3. Consulta a G2, G3 y G4 sobre D-016, audiencias, scopes y clientes

Pendiente de respuesta; **no se cierra D-016 ni ninguna otra decisión**. Consulta
preparada, no mensaje enviado. Fuente normativa revisada:
`specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml` actual; no se
usan catálogos antiguos. `identity-api` (audience) no se confunde con `identity.api`
(OAuth scope), ni con un permiso de negocio.

### Preguntas y respuestas solicitadas

1. **D-016 / audiencias:** actualmente `aud=identity-api` es **provisional** para
   access tokens; el ID token usa `aud=client_id`. ¿Confirman mantener
   `aud=identity-api` en fase A o exigen una URI controlada por G1? Indique por
   módulo qué audiencia de su API validar en fase A y qué queda diferido a fase B,
   y configurarían su consumidor para rechazar audiencia distinta. La respuesta
   no debe salir del propio access token; validación explícita por consumidor.
2. **Scopes:** OpenAPI actual publica exactamente `openid`, `profile`, `email`,
   `offline_access`, `identity.api` (`scopes_supported`, ejemplo `openid profile
   email identity.api`, `offline_access` según necesidad de refresh). ¿Qué subconjunto
   necesita cada cliente? `openid` para OIDC/ID token; `profile`/`email` solo si
   necesita esos claims; `offline_access` solo si necesita refresh token; `identity.api`
   para acceso identity API según registro. **No se solicita scope nuevo.**
   Según D-003, G1 emite roles/permisos y no interpreta scopes; `scopeRef` se
   trata como opaco; autorización de negocio por permisos/roles, no scope.
3. **Identificadores de clientes y URI de redirección:** por cada cliente de
   G2/G3/G4 indicar `client_id`; cliente público vs confidencial; `client_secret`
   solo si confidencial y sin exponerlo en repositorio; `token_endpoint_auth_method`
   (`none`, `client_secret_basic`, `client_secret_post`); **lista exacta de
   `redirect_uri` registradas** (sin wildcards, sin normalización laxa); y, si
   usa logout, `post_logout_redirect_uri` exactas. Confirmar PKCE S256 obligatorio
   y propiedad del `state`, `nonce` y `code_verifier`.
4. **Logout:** ¿enviarán `id_token_hint`, usarán cookie del proveedor, o soportan
   ambos? Sin cookie ni hint válidos no se revoca ninguna sesión ajena. Confirmar
   protección CSRF en POST y que `sid` coincidente sea necesario; no añadir
   credenciales/contrato nuevo.

### Mensaje concreto listo para enviar a G2, G3 y G4

```text
Asunto: D-016 fase A — clientes, audiencias, scopes y URIs de G1

G1 solicita respuesta por módulo (G2/G3/G4), sin aprobar D-016 unilateralmente:

1. ¿Confirman `aud=identity-api` como audiencia provisional del access token en
   fase A, o proponen una URI controlada por G1? Indique audiencia(s) de su API a
   validar ahora y en fase B, y rechazo si `aud` no coincide. Confirmen validar
   `aud=client_id` del ID token por separado. (`identity-api` no es `identity.api`.)
2. ¿Qué scopes necesitan? Elijan subconjunto de openid, profile, email,
   offline_access, identity.api; no se solicita ninguno nuevo. `scopeRef` se trata
   como opaco; roles/permisos no son scopes OAuth nuevos. ¿Confirman que no hace
   falta scope adicional para fase A?
3. Indique `client_id`, tipo público/confidencial y `token_endpoint_auth_method`.
   Si es confidencial, canal seguro para `client_secret`, nunca en repo. PKCE S256.
4. Proporcione lista exacta de `redirect_uri` y, si aplica, de
   `post_logout_redirect_uri`. Sin wildcards.
5. ¿Usarán `id_token_hint`, cookie `__Host-g1.session`, o ambos en logout? No se
   revoca sesión sin credencial válida; si ambas fuentes `sid` difieren, se rechaza.
```

Respuesta pendiente de G2/G3/G4 y aprobación de gobierno. **D-016 sigue abierta;
no se modifica OpenAPI ni se cierran D-001/D-012.**

## 4. Dictamen de la revisión de PR #11 (DEV5)

Alcance revisado: build de React reproducible con `npm ci`/`npm run build`, POST
real del selector en `continueAuthorization.ts`, antiforgery
`X-XSRF-TOKEN`/`__Host-g1.antiforgery`, ausencia de OAuth duplicado y de tokens en
el navegador, CI con Node 24/axe/Playwright/`G1_RUN_SELECTOR_E2E=1`, documentación
T058/T063, OpenAPI sin cambios incompatibles y respeto de decisiones vigentes.

**Resultado: no se han encontrado defectos atribuibles a DEV5.** La evidencia
reportada (185 aprobadas, 0 fallidas, 2 omitidas) es coherente con el estado de
las ramas: las omisiones son T053/T061 y dependen de trabajo externo a DEV5.

Bloqueos externos identificados:

- Revocación integrada de `/connect/revoke` pendiente de re-run con DEV2 (DEV2).
  Registro histórico PR11 no equivale a aprobar request `{}`: contrato/OAuth exigen
  form `token=...`; `{}` se rechaza. Si el observado `{}` era respuesta, no request,
  es defecto de respuesta ya tratado por separado por DEV2.
- `/api/v1/identity/me` debe estar disponible para completar T061 (DEV2).
- El bloqueo de CSP observado por DEV5 era real: `form-action 'self'` cortaba la
  cadena de redirección tras el `303` del selector hacia el `redirect_uri` del
  cliente. Se reproduce con las ramas DEV2 `6464dce8` + DEV5 `14636b32`: el
  navegador abortaba `/connect/authorize` y la prueba E2E caducaba esperando el
  callback. **No era `response_mode=form_post`.**

Corrección DEV1 aplicada en esta rama: la respuesta GET que contiene el
formulario añade a `form-action` **únicamente** el origen del `redirect_uri`
validado por OpenIddict. La URI se toma de la solicitud OpenIddict validada y
conservada por el enlazador del flujo (el request token se persiste cifrado como
JWE, por lo que no puede leerse de su payload) y se vuelve a validar con
`IOpenIddictApplicationManager.ValidateRedirectUriAsync`. La respuesta `303`, los
recursos estáticos, las páginas de error y Swagger conservan la CSP estricta; no
se usan comodines, `unsafe-inline` ni excepciones globales.

Verificación: con DEV2+DEV5+corrección DEV1, la prueba
`HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage` pasa en
Chromium y la CSP observada es `form-action 'self' https://localhost:3000`.
`LogoutClearsSessionAndRejectsRefreshToken` también pasa con el proveedor
reiniciado. Los fallos intermitentes restantes se debieron al limitador de
peticiones (HTTP 429) por ejecuciones consecutivas, no a la CSP.

**Recomendación**: no fusionar PR #11 ni ninguna otra PR desde esta rama. Una vez
integradas las correcciones DEV1 y las dependencias DEV2, DEV5 debe poder cerrar
su revisión sin cambios propios. T030, T056, T064 y T065 permanecen pendientes.

## 5. T056 — CI programada con Firefox y Chromium obligatorio (preparación; no implementada)

**Dirección acordada.** En `.github/workflows/ci-g1-identity.yml` mantener un job
`build-test` en **cada PR**: Chromium sigue obligatorio, `G1_RUN_SELECTOR_E2E=1`,
`playwright.ps1 install --with-deps chromium`, `Chromium.LaunchAsync`, contrato,
oasdiff, Redocly y escaneo de secretos. Añadir, en una **ejecución `schedule`**
separada que no sustituya ni condicione la PR, job `browser-scheduled`:

- `G1_PLAYWRIGHT_BROWSER=firefox`, `G1_RUN_SELECTOR_E2E=1`;
- `playwright.ps1 install --with-deps firefox`;
- mismo `dotnet test --solution G1.Identity.slnx -c Release --no-build` tras build;
- fixture selecciona `_playwright.Firefox.LaunchAsync()` con
  `G1_PLAYWRIGHT_BROWSER=firefox`, default `chromium`; **no saltar tests** ni
  reportar éxito por falta de Firefox;
- repetir suites E2E/a11y/storage reales y, para cerrar `SC-005`, proveedor OIDC
  integrado, `/api/v1/identity/me`, logout y revocación. `T056` también exige
  conservar `oasdiff breaking`, `@redocly/cli lint`, `scripts/export-openapi.sh
  check`, escaneo secretos y revisar `T053/T057`.

**Dependencia exacta:** archivos compartidos `.github/workflows/ci-g1-identity.yml`
y `tests/G1.Identity.E2E/SelectorBrowserFixture.cs` (y `G1.Identity.E2E.csproj`
si hace falta); `tests/G1.Identity.E2E` pertenece a DEV5 y el workflow se coordina
con DEV5/PR #11 antes de modificar. No modificar DEV2 ni main. Sin acuerdo con
DEV5 no se aplica un patch parcial. **No se implementa T056 ni se marca completa;
`T030`, `T064`, `T065` tampoco.**
