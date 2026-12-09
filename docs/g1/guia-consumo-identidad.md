# Guía de consumo de identidad G1

Para G2 (Gestión Deportiva), G3 (Socios y Cuotas) y G4 (Comunicaciones y
Equipaciones). La fuente normativa del runtime actual es [OpenAPI 3.1, versión
`1.0.0`][openapi]; la propuesta acordada es [OpenAPI 3.1, versión `2.0.0`][openapi2].
Consulta las [reglas del contrato][contrato] y su [CHANGELOG][changelog].

> **Alcance contractual:** las secciones 1–14 describen el contrato `1.0.0`,
> que es el que sirve el runtime actual de esta rama. El acuerdo de
> integración [`G1.md` v1.1][g1] ya está incorporado a la especificación y al
> contrato propuesto [`2.0.0`][openapi2]. El resumen siguiente recoge los cambios y
> el estado de implementación; la 2.0.0 **no se declara desplegada** hasta
> completar T073–T093.

## Resumen de la actualización 2.0.0 propuesta (G1.md v1.1)

> **Estado**: propuesta contractual. El runtime de esta rama sigue en 1.0.0.
> No uses esta sección para asumir que los cinco clientes, las cuatro
> audiencias o los tres endpoints ya están desplegados. La implementación se
> reparte en T073–T093 de [`tasks.md`][tasks].

### Clientes

| Cliente | Tipo | Flujo | Callback | Refresh |
| --- | --- | --- | --- | --- |
| `g2-web` | Público | Authorization Code + PKCE S256 | `https://localhost:5173/auth/callback` | No |
| `g3-web` | Público | Authorization Code + PKCE S256 | ídem | No |
| `g4-web` | Público | Authorization Code + PKCE S256 | ídem | No |
| `g3-service` | Confidencial | Client Credentials | — | No |
| `g4-service` | Confidencial | Client Credentials | — | No |

Los clientes web usan `token_endpoint_auth_method=none` y no tienen secreto.
`cli_mock_spa` es un fixture interno del mock y no forma parte de los clientes
intergrupales.

### Audiencias, scopes y permisos

| Recurso | Audiencia | Scope |
| --- | --- | --- |
| API de identidad G1 | `identity-api` | `identity.api` |
| API deportiva G2 | `deportiva-api` | `deportiva.api` |
| API de socios G3 | `socios-api` | `socios.api` |
| API de G4 | `g4-api` | `g4.api` |

Cada access token tiene una sola audiencia. `g3-service` recibe
`identity.users.verify` para `identity-api`. `g4-service` recibe
`identity.contacts.read` para `identity-api`, `deportiva.scope.read` y
`deportiva.integration.read` para `deportiva-api`, y
`socios.quota.status.read`, `socios.events.read` y
`socios.recipients.resolve` para `socios-api`. Los roles no conceden permisos
y `RolePermission` no rellena el claim `permissions`.

### Endpoints

| Operación | Token | Respuesta |
| --- | --- | --- |
| `GET /api/v1/identity/users/{userId}/verification` | Servicio con `identity.users.verify` | `200 {userId, status}` o `404 USER_NOT_FOUND` |
| `GET /api/v1/identity/me/delegations/{subjectUserId}` | Usuario tutor con `identity-api` | `200 {subjectUserId, status, modules}` o `404 DELEGATION_NOT_FOUND` |
| `POST /api/v1/identity/contacts/lookup` | Servicio con `identity.contacts.read` | `200 {items}`; solo canales verificados y consentidos |

Los tres aplican auditoría y minimización. Contactos admite
`purpose=club-notification` y entre 1 y 100 `userIds`; más de 100 devuelve
`400 INVALID_REQUEST`.

### Errores y migración

Los tres contratos intergrupales usan `INVALID_REQUEST`, `UNAUTHENTICATED`,
`FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `NOT_FOUND` y
`RATE_LIMITED`. Los endpoints existentes conservan `identity.*`, incluido
`identity.internal_error`; la 2.0.0 no publica `INTERNAL_ERROR` porque G1.md no
lo enumera. La equivalencia y el impacto están en la
[nota de migración][migracion]. Mientras el runtime siga en 1.0.0, devolverá
los códigos antiguos también en los tres endpoints.

### Qué no cambia

- Las rutas siguen en `/api/v1/identity`; la versión `2.0.0` es la del
  documento OpenAPI.
- La cookie de sesión se conserva para los endpoints de usuario existentes;
  D-001 sigue abierta.
- `cli_mock_spa` se conserva como fixture interno.
- La 1.0.0 permanece en [`openapi.v1.yaml`][openapi] como referencia histórica.

### Qué debes hacer tú

1. No empieces a integrar la 2.0.0 hasta que DEV1 confirme la disponibilidad
   del runtime y la PR contractual esté revisada.
2. Si vas a preparar el cliente, genera tipos desde [`openapi.v2.yaml`][openapi2]
   en una rama de tu módulo, sin sustituir aún la 1.0.0.
3. Revisa tu mapeo de errores y tu configuración de audiencia.
4. No solicites `offline_access` ni refresh tokens.
5. Para servicio, lee el secreto de configuración externa; nunca lo incluyas
   en el repositorio ni en el navegador.

**Estado de la rama:** el host publica Swagger y el documento OpenAPI, y
registra sesiones, logout de la API y catálogos. Dispone del montaje del
selector y su POST; el arranque normal aún no registra el proveedor OIDC,
la persistencia ni los endpoints de fixtures. `GET /api/v1/identity/me`,
`GET /api/v1/identity/users/{userId}/summary` y
`POST /api/v1/identity/users/lookup` están implementados en esta rama y
cubiertos por las pruebas de contrato; la integración del host normal con un
access token Bearer real sigue pendiente. Puedes generar el cliente ya;
consulta la [matriz de pruebas][cobertura] y la
[validación de fase A][validacion] para distinguir la cobertura de esta rama
de las pruebas temporales con DEV2.

## Arranque local

Desde la raíz del repositorio, con el SDK .NET `10.0.404`:

```powershell
dotnet dev-certs https --trust
dotnet run --project src/G1.Identity.Mock --launch-profile Development
```

Abre [Swagger UI en local](https://localhost:7180/swagger) o consulta el
[documento del host](https://localhost:7180/openapi/v1.json). Ambos se sirven
solo en `Development` y `Testing`. Usa HTTPS con un certificado de desarrollo
de confianza para probar OIDC y cookies. Genera el build de la UI antes de
compilar el host, como indica el [README del selector][selector]. Sus assets
se sirven en `/identity-ui` y el documento con contexto, en
`/identity/select-persona`. El recorrido completo requiere integrar OIDC y
registrar el listado de personas en el arranque.

Usa solo datos ficticios. La persistencia en memoria aprobada para el alcance
académico es volátil y los datos se pierden al reiniciar ([ADR-0002][adr2]).

## Generar un cliente desde OpenAPI

Fija la revisión de `openapi.v1.yaml` que consume tu módulo y la versión del
generador. Por ejemplo, con Node.js LTS, desde la raíz de tu proyecto
TypeScript, copia allí el documento normativo y ejecuta:

```powershell
npx --yes openapi-typescript@7.13.0 ./openapi.v1.yaml -o ./g1-identity.d.ts
npm install --save-exact openapi-fetch@0.17.0
```

El primer comando genera los tipos de rutas, parámetros y respuestas. El
segundo permite crear el cliente HTTP tipado; conserva el lockfile en el
proyecto consumidor. Este ejemplo recibe el access token de una biblioteca
OIDC y apunta al origen de G1 configurado en tu módulo:

```typescript
import createClient from 'openapi-fetch';
import type { paths } from './g1-identity';

export async function getCurrentIdentity(baseUrl: string, accessToken: string) {
    const client = createClient<paths>({ baseUrl });
    return client.GET('/api/v1/identity/me', {
        headers: { Authorization: `Bearer ${accessToken}` },
    });
}
```

Comprueba el estado HTTP antes de usar `data`; procesa `error` si la llamada
falla. Los tipos generados no validan tokens ni sustituyen a la biblioteca
OIDC, y no verifican por sí solos el JSON recibido.

## Configurar OIDC y PKCE S256

| Parámetro | Valor o regla |
| --- | --- |
| Emisor local | `https://localhost:7180` |
| Descubrimiento | `GET /.well-known/openid-configuration`; comprueba que `issuer` coincida con el configurado y usa los endpoints y `jwks_uri` anunciados. |
| Cliente del [quickstart][quickstart] | `cli_mock_spa`, cliente público registrado por el proveedor de DEV2 en el entorno temporal; no se registra en el arranque normal de esta rama. |
| URI de retorno del quickstart | `https://localhost:3000/callback`, para el ejemplo local; la URI usada debe coincidir exactamente con la registrada para el cliente. |
| Scopes | `openid profile email identity.api` para el ejemplo; añade `offline_access` si necesitas refresh. Son los scopes de G1, no permisos de otros módulos. |
| Flujo | `response_type=code` y `code_challenge_method=S256`; v1 no admite `plain`, flujo implícito, password grant ni `client_credentials` para identidad de usuario. |

1. Inicia `GET /connect/authorize` con el cliente, la URI registrada, los
   scopes, `state` y `nonce` nuevos y el challenge PKCE. S256 usa
   `BASE64URL(SHA256(code_verifier))` sin relleno; el verifier tiene de 43 a
   128 caracteres. Conserva el verifier, `state` y `nonce` solo durante la
   transacción en el cliente OIDC.
2. Si no hay sesión, DEV2 redirige primero a `/connect/authorize` con la
   referencia de autorización cacheada y luego al selector. Al elegir una
   persona, el navegador envía un POST nativo con el contexto y antiforgery;
   el servidor responde `303` a la autorización cacheada y esta continúa al
   callback registrado. El contrato también prevé `mock_persona` en
   desarrollo para automatización; la prueba con React usó el selector.
   Comprueba `state` en el callback antes de usar el código. Si no coincide
   o hay error, aborta.
3. Canjea el código una sola vez en `POST /connect/token` como
   `application/x-www-form-urlencoded`, con `grant_type=authorization_code`,
   `client_id`, `code`, la misma `redirect_uri` y `code_verifier`. El cliente
   público no usa secreto. El proveedor solo emite tokens en ese endpoint.
4. Valida el ID token con la biblioteca OIDC, incluido el `nonce` de la
   transacción. Envía el access token como Bearer a la API de G1. No uses el
   ID token como credencial de API.

| Token | Uso y validación |
| --- | --- |
| ID token | Identifica al usuario ante el cliente OIDC. Valida firma con JWKS, `iss`, vigencia y `nonce`; `aud` corresponde al `client_id`. |
| Access token | Autoriza llamadas Bearer a la API destinataria. La API valida firma con JWKS, `iss`, vigencia (`exp` y `nbf` cuando corresponda), su audiencia y sus políticas de scopes y permisos. El contrato v1 de G1 usa `aud=identity-api`, **provisional por D-016**. |
| Refresh token | Opaco y rotativo. Se canjea en `/connect/token` con `grant_type=refresh_token`; sustituye el anterior por el nuevo. No sirve como Bearer para la API. |

No aceptes un access token en G2, G3 o G4 solo por su firma ni por el scope
`identity.api`. Cada API debe rechazarlo si no tiene esa audiencia
explícitamente autorizada. La matriz definitiva sigue abierta en
[D-016][d016]. El contrato contempla también `__Host-g1.session` (`HttpOnly`,
`Secure`, `SameSite=Lax`); las escrituras con cookie requieren antiforgery.
El ejemplo Bearer no decide BFF frente a SPA ([D-001][d001]).

### Sesión activa en `/me`, `/summary` y `/lookup`

Los tres endpoints exigen una sesión activa, no solo un JWT con firma válida.
Sin credencial, la API responde `401` con `identity.session.required`. Con una
credencial presente pero sin `sid`, o con una sesión revocada, caducada, ajena
o inexistente, responde `401` con `identity.session.invalid`. Si la sesión es
válida pero falta el permiso exigido por `/summary` o `/lookup`, responde
`403` con `identity.permission.denied`. `/me` no exige un permiso adicional.

En OpenAPI, `/me` declara `Cache-Control: no-store` en el `200`; las pruebas
de contrato verifican la cabecera en los tres endpoints, pero falta
comprobarla en el host integrado. La comprobación de sesión se hace contra el
almacén del host: un token de otro proveedor o un `sid` que no exista en ese
almacén no basta. Las pruebas de contrato cubren estos casos; la repetición
con el proveedor OIDC integrado sigue pendiente.

### Flujo verificado y aceptación pendiente de `/me`

La [prueba con el proveedor de DEV2][e2e] recorrió en Chromium la autorización
cacheada, el POST nativo, el callback y el canje PKCE S256 (`200`). El
proveedor y el callback compartían `https://localhost:3000` en el primer
entorno temporal. Con el proveedor en el puerto `7180` y el callback en el
`3000`, esa primera composición bloqueó la navegación por la política
`form-action 'self'`. La composición temporal posterior pasó también entre
orígenes al autorizar el destino de retorno validado.

En la ejecución E2E registrada en la [validación de fase A][validacion]
(1 de diciembre de 2026), el host temporal de DEV2 devolvió `404` con un
Bearer real en `GET /api/v1/identity/me`; ese resultado es histórico y no
describe el endpoint de esta rama. El endpoint está
implementado y cubierto por las pruebas de contrato, pero la prueba E2E con
un host que lo monte y comparta el almacén de sesiones sigue pendiente.
Cuando se ejecute, usa el cliente del ejemplo anterior con un access token
vigente y registra el `200` autenticado. Para SC-001, el recorrido desde un
clon debe completarse en 15 minutos o menos. No registres códigos, tokens ni
secretos.

## Identidad, permisos y contacto

- Usa `userId` de `/api/v1/identity/me` como referencia opaca. `roles` y
  `permissions` representan los códigos efectivos; no son el catálogo ni
  la matriz completa. Los claims del JWT son una fotografía al emitirlo.
- Consulta `GET /api/v1/identity/catalog/roles` y
  `GET /api/v1/identity/catalog/permissions`: v1 define 10 roles y 3 permisos
  propios de G1, con `catalogVersion: 1.0.0-provisional`, `provisional: true` y
  `ETag`. Ignora campos nuevos y trata los permisos desconocidos como no
  concedidos. La matriz aprobada para fase A está en la [especificación][spec].
- Para `GET /api/v1/identity/users/{userId}/summary` se requiere
  `identity.users.summary.read`; para `POST /api/v1/identity/users/lookup`,
  `identity.users.lookup`. Envía entre 1 y 100 identificadores únicos por
  lote y trata `users` y `missing` por separado. `identity.admin` está
  reservado para operaciones futuras; v1 no ofrece administración de usuarios.
- Según [D-003][d003], cada módulo resuelve los ámbitos con `userId` y sus
  propios datos: por ejemplo, G2 resuelve los equipos de un entrenador. Un
  rol de G1 no acredita por sí solo acceso a un recurso del módulo.
- Según [D-017][d017], `/me` expone el correo propio y `GET /connect/userinfo`
  devuelve claims del usuario autenticado: `sub`, `name` cuando corresponda,
  y `email` y `email_verified` con scope `email`. No hay scope `phone`.
  Los resúmenes de terceros no incluyen correo, teléfono ni datos del tutor.
  G4 obtiene el contacto de terceros de G3 cuando exista su contrato.

## Errores y cabeceras

La API de identidad usa `application/problem+json` (RFC 9457). Usa `code`
para decidir el tratamiento; `type`, `title`, `status` y `traceId` también
son obligatorios en OpenAPI. `detail`, `instance` y `errors` pueden aparecer.

| HTTP | `code` | Qué indica |
| --- | --- | --- |
| `400` | `identity.request.invalid` | Petición inválida; revisa parámetros, cuerpo o cabeceras. |
| `401` | `identity.session.required` | Falta la credencial. |
| `401` | `identity.session.invalid` | Credencial válida sin sesión activa: caducada, revocada, ajena o inexistente. |
| `403` | `identity.permission.denied` | La identidad es válida, pero no tiene el permiso. |
| `404` | `identity.user.not_found` | Recurso inexistente o no visible. |
| `429` | `identity.rate_limited` | Límite superado; respeta `Retry-After`. |
| `500` | `identity.internal_error` | Fallo interno sin detalles del servidor. |

Los errores del protocolo OAuth usan `error` y, según la respuesta,
`error_description`, `error_uri` o `state`. Por ejemplo, un código reutilizado
o un verifier incorrecto produce `invalid_grant` en el canje. Comprueba el
estado y el `Content-Type` de cada respuesta: `userinfo` documenta
`WWW-Authenticate: Bearer` y `application/problem+json` para `401`, y los
`429` remiten al problema común. Usa `X-Correlation-ID` y `traceId` para
diagnóstico; respeta `Cache-Control: no-store` y no intentes leer JSON de un
`204` o del `200` vacío de `/connect/revoke`.

## Logout, revocación y expiración

- `POST /api/v1/identity/logout` revoca la sesión actual y sus refresh
  tokens. Para otras sesiones propias, usa
  `DELETE /api/v1/identity/sessions/{sessionId}` o envía
  `{"keepCurrentSession":true}` a `POST /api/v1/identity/sessions/revoke-all`
  para conservar la actual. La API devuelve `204` en éxito.
- `GET` o `POST /connect/logout` cierra la sesión del proveedor OIDC. Si
  envías `post_logout_redirect_uri`, debe coincidir exactamente con una URI
  registrada. `POST /connect/revoke` revoca un token mediante RFC 7009; su
  `200` vacío tampoco distingue un token ya inválido.
- En G1, la revocación de la sesión o del refresh debe surtir efecto en la
  siguiente validación: tras el logout, `/me`, `/summary` y `/lookup` rechazan
  la sesión con `401 identity.session.invalid`, y el refresh revocado no puede
  volver a canjearse. Las pruebas de contrato de la rama cubren la revocación
  con sesiones de prueba; falta repetirlo con sesiones emitidas por el
  proveedor integrado.
- Un access token JWT ya emitido puede seguir siendo válido en otra API que
  lo acepte expresamente y lo valide de forma local hasta su `exp`. Su vida
  por defecto es de cinco minutos en desarrollo y pruebas. No hay
  introspección en v1 ni garantía de revocación instantánea del JWT fuera de
  G1 ([D-004][d004], [D-005][d005]). Comprueba la revocación y la caducidad
  por separado.

## Fixtures y sustitución del proveedor

En `Development` y `Testing`, `GET /api/v1/identity/mock/personas` publica
los 15 perfiles ficticios con `fixtureVersion` y paginación (`pageSize`
máximo 100). `POST /api/v1/identity/mock/reset` restaura personas, sesiones
y tokens, de forma idempotente, con `204` y sin token de reset. Ambas rutas
devuelven `404` fuera de esos entornos. Resetea solo tu instancia de pruebas.
Las cuatro claves `token.*` de la [especificación][spec] son escenarios de
token, no personas, y no crean una vía de emisión fuera de `/connect/token`.

Para cambiar de proveedor, conserva el cliente de negocio sobre el
contrato y configura por entorno el emisor OIDC, el cliente registrado y sus
credenciales si corresponde, las URI registradas y las claves públicas de
confianza obtenidas por descubrimiento/JWKS. No fijes una clave efímera en el
código ni heredes la audiencia del mock para otro despliegue. Repite las
pruebas de identidad, permisos, errores y rechazo de credenciales fuera de
la configuración esperada. La prueba de humo aislada de T072 pasó: el
consumidor de prueba cambió de emisor, cliente y firma sin cambiar su
código de negocio, con discovery y JWKS controlados. La sustitución de un
proveedor desplegado por el servidor definitivo sigue sin verificarse.

## Validación pendiente

- **DEV1:** revisión de exactitud contractual de esta guía (T058/FR-049) y
  del CHANGELOG (T063/FR-050).
- **DEV5:** ejecutar la prueba E2E de `/me` contra un host que monte el
  endpoint y comparta el almacén de sesiones; registrar el `200`, el
  `sessionId` y el `401 identity.session.invalid` tras el logout (T053).
- **G2, G3 o G4:** cuando el host integre el registro del cliente, OIDC,
  fixtures y `/me`, seguir la guía desde un clon y registrar un `200` de
  `/me` en 15 minutos o menos (SC-001). Falta además ejecutar con el host
  integrado las comprobaciones de audiencias, contacto y revocación.
- **2.0.0 propuesta:** no se declara disponible hasta completar T073–T093.
  La implementación de clientes, audiencias, permisos y endpoints debe
  integrarse y probarse; esta guía solo describe el contrato acordado.

[openapi]: ../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml
[openapi2]: ../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
[g1]: G1.md
[migracion]: ../../specs/001-g1-identidad-contrato-mock/contracts/MIGRATION-v2.md
[tasks]: ../../specs/001-g1-identidad-contrato-mock/tasks.md
[contrato]: ../../specs/001-g1-identidad-contrato-mock/contracts/README.md
[changelog]: CHANGELOG-contrato.md
[cobertura]: ../../tests/G1.Identity.ContractTests/README.md
[adr2]: ../decisions/ADR-0002-inmemory-persistencia-academica.md
[quickstart]: ../../specs/001-g1-identidad-contrato-mock/quickstart.md
[selector]: ../../src/G1.Identity.Mock.Ui/README.md
[e2e]: ../../tests/G1.Identity.E2E/README.md#flujo-oauth-con-proveedor-externo-t053t070
[validacion]: validacion-fase-a.md
[spec]: ../../specs/001-g1-identidad-contrato-mock/spec.md#55-superficie-del-contrato
[d001]: ../decisions/pending-decisions.md#d-001-bff-con-cookies-o-spa-pública-con-tokens
[d003]: ../decisions/pending-decisions.md#d-003-ámbitos-de-rol-y-propiedad-de-los-ámbitos
[d004]: ../decisions/pending-decisions.md#d-004-duración-de-tokens-refresco-y-sesión
[d005]: ../decisions/pending-decisions.md#d-005-estrategia-de-revocación
[d016]: ../decisions/pending-decisions.md#d-016-audiencias-definitivas-por-api
[d017]: ../decisions/pending-decisions.md#d-017-fuente-de-datos-de-contacto-para-g4
