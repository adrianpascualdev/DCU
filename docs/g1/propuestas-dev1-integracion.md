# Propuestas DEV1 posteriores a PR #12 (solo propuestas)

Estado: **propuestas pendientes de aprobación**. Este documento no implementa T049,
no modifica el contrato OpenAPI v1, no marca T030/T056/T064/T065 como completadas
y no cierra ninguna decisión pendiente (D-001, D-012, D-016).

## 1. T049 — casos de token preparados para el mock (FR-035 / FR-036)

Responsable de la implementación: DEV2. T049 sigue `[ ]` en `tasks.md`.

### Objetivo

Disponer de cuatro casos reproducibles —`token.expired`, `token.revoked`,
`token.wrong-audience` y `token.invalid-signature`— sin crear una vía de emisión
alternativa a `/connect/token`.

### Diseño propuesto

1. `Fixtures/EdgeCaseTokens.cs` expone un catálogo **de descriptores**, nunca tokens
   prefabricados ni claves privadas. Cada descriptor indica el caso, la persona
   ficticia (`sub`/`sid`) y la mutación aplicable al JWT que emite OpenIddict.
2. La selección del caso se solicita mediante un valor controlado por el fixture de
   pruebas (por ejemplo un `scope` de prueba registrado o un claim de solicitud
   incluido en el `authorization_request` de la prueba), validado contra una lista
   blanca. No es un parámetro libre del cliente ni un interruptor público.
3. La mutación se aplica **dentro del handler de `/connect/token`**: sigue siendo
   OpenIddict quien firma y emite, con `iss`, `jti` y metadatos coherentes. No se
   construyen JWT en otro endpoint ni se escriben tokens en el código fuente.
   - `token.expired`: `exp` anterior a `now` respetando la tolerancia de 2 min.
   - `token.revoked`: JWT bien formado cuyo `jti` se marca como revocado en el
     almacén de OpenIddict tras la emisión.
   - `token.wrong-audience`: `aud` distinto de `identity-api`, sin tocar el ID token.
   - `token.invalid-signature`: firmado con una clave de prueba no publicada en
     `/jwks.json`; la clave privada no se expone en el repositorio.
4. Disponible solo en `Development`/`Testing`; en otros entornos el caso se ignora
   y el flujo emite un token normal. `/api/v1/identity/mock/reset` restaura el
   catálogo y las revocaciones.

### Reproducibilidad y separación de datos

- Cada caso usa una persona ficticia distinta, con `sub`/`sid` propietario G1 y sin
  datos de contacto de G2/G3/G4 (D-017).
- La ejecución se documenta en `quickstart.md` con una secuencia de `curl`:
  autorización PKCE → canje en `/connect/token` → llamada a `/api/v1/identity/me`
  → reset. No depende del orden de las pruebas ni de estado compartido.
- El reinicio del proceso y `mock/reset` deben dar el mismo resultado.

### Errores y pruebas

- `/api/v1/identity/me` devuelve `401 application/problem+json` con `code` estable
  (`token.expired`, `token.revoked`, `token.wrong-audience`,
  `token.invalid-signature`), `traceId` y `detail` sin detalles internos, tokens ni
  identificadores de usuario. Los endpoints OAuth usan `invalid_grant`/
  `invalid_token` del estándar, sin `error_description` sensible.
- Pruebas de contrato: los cuatro casos, el rechazo en `Production`, la ausencia de
  emisión fuera de `/connect/token`, la no aparición de la clave de prueba en JWKS
  y la idempotencia de `mock/reset`.

### Impacto contractual

Los cuatro `code` no figuran hoy en `openapi.v1.yaml`. La propuesta **no modifica**
el contrato: si se aprueba exponerlos como valores documentados, hace falta una
adicción no rupturista (enum/examples de `ProblemDetails.code`) revisada por el
dueño del contrato. D-016 permanece abierta: `identity-api` sigue siendo provisional.

## 2. Logout OIDC sin `id_token_hint` y sin afectar a sesiones ajenas

Responsables: DEV2 (`/connect/logout`) y DEV4 (sesiones/auditoría). Solo propuesta.

### Problema

`id_token_hint` es opcional en el contrato (FR-024), pero un navegador que solo
tiene la cookie de sesión del proveedor necesita cerrar **su propia** sesión OIDC
sin aportar un ID token y sin revocar la de otros usuarios.

### Diseño propuesto

1. `/connect/logout` resuelve la sesión en este orden, sin inferirla de un
   `client_id` suelto:
   1. cookie de autenticación del proveedor (`__Host-g1.session`): validar firma,
      caducidad y `SameSite`; obtener `sid` y `sub` del principal.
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

## 3. Consulta a G2/G3/G4 sobre D-016, audiencias y scopes

Pendiente de respuesta; **no se cierra ninguna decisión** con esta propuesta.

1. **D-016 (audiencias)**: ¿se mantiene `aud=identity-api` como valor provisional
   del access token en la fase A o se sustituye por una URI controlada por G1? El
   ID token usa `aud=client_id`. ¿Qué validación deben aplicar G2/G3/G4 ya en la
   fase A y cuál queda diferida a la fase B?
2. **Scopes**: hoy se publican `openid`, `profile`, `email`, `offline_access` e
   `identity.api`. Según D-003, G1 emite roles/permisos y no interpreta scopes;
   ¿confirman que los módulos tratan `scopeRef` como opaco y que no necesitan un
   scope nuevo para la fase A?
3. **Logout**: ¿sus clientes enviarán `id_token_hint` o dependerán de la cookie
   del proveedor? ¿Aceptan que, sin cookie ni hint válidos, no se revoque ninguna
   sesión ajena?
4. **Redirecciones**: ¿qué `post_logout_redirect_uri` deben registrar por cliente
   para la coincidencia exacta?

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

- `POST /connect/revoke` debe aceptar el cuerpo `{}` que envía el cliente (DEV2).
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
