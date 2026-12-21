# Guía de consumo de identidad G1

Para G2 (Gestión Deportiva), G3 (Socios y Cuotas) y G4 (Comunicaciones y
Equipaciones). La fuente normativa del runtime actual es [OpenAPI 3.1, versión
`2.0.0`][openapi2]; [OpenAPI 3.1, versión `1.0.0`][openapi] se conserva como
contrato histórico. Consulta las [reglas del contrato][contrato] y su
[CHANGELOG][changelog].

> **Alcance contractual:** el runtime de esta rama publica el contrato `2.0.0`
> en `/openapi/v1.json` y Swagger UI, con clientes, G1.Smart, permisos
> explícitos y los tres endpoints intergrupales. T083 fue aceptada con
> **34/34**, incluida la cookie de sesión dedicada A35; las demás decisiones
> se cierran por separado. Las secciones
> históricas de la `1.0.0` se conservan para consumidores existentes.

## Integración con el contrato 2.0.0 vigente

> **Estado:** el contrato 2.0.0 está publicado por el runtime de referencia;
> `openapi.v2.yaml` es la fuente normativa y `openapi.v1.yaml` permanece como
> histórico. Las conformidades formales de tareas y decisiones no se sustituyen
> por esta publicación técnica.

### Clientes públicos y confidenciales

| Cliente | Tipo | Flujo | Origen de desarrollo | Callback | Refresh |
| --- | --- | --- | --- | --- | --- |
| `g2-web` | Público | Authorization Code + PKCE S256 | `https://localhost:5173` | `/auth/callback` | No |
| `g3-web` | Público | Authorization Code + PKCE S256 | `https://localhost:5173` | `/auth/callback` | No |
| `g4-web` | Público | Authorization Code + PKCE S256 | `https://localhost:5173` | `/auth/callback` | No |
| `g3-service` | Confidencial | Client Credentials | Backend G3 | No aplica | No |
| `g4-service` | Confidencial | Client Credentials | Backend G4 | No aplica | No |

Los tres frontends usan `token_endpoint_auth_method=none`, no tienen
`client_secret` y se ejecutan por separado durante el desarrollo. El retorno
posterior al logout es `https://localhost:5173/auth/logout-callback`. Las URI
registradas son la combinación exacta de origen y ruta; no se admiten
comodines.

Los clientes de servicio son confidenciales, no se ejecutan en navegador y
obtienen el secreto del gestor de secretos del entorno. `cli_mock_spa` sigue
siendo un fixture interno de `Development`/`Testing`, con refresh tokens para
las pruebas E2E históricas; **no es un cliente intergrupal** y no debe usarse
en G2, G3 ni G4.

### Parámetros de autorización y PKCE

| Parámetro | Regla |
| --- | --- |
| `authorization_endpoint` y `token_endpoint` | Se obtienen del descubrimiento del emisor configurado; no se fijan en el código. |
| `client_id` | El propio del módulo: `g2-web`, `g3-web` o `g4-web`. |
| `response_type` | `code`. |
| `redirect_uri` | `https://localhost:5173/auth/callback` en desarrollo; la misma registrada, sin parámetros ni comodines. |
| `scope` | `openid profile` más un único scope de recurso permitido para ese cliente. |
| `email` | Solo si el cliente tiene concedido el scope y una función concreta necesita el correo. Ninguno de los tres clientes web intergrupales lo tiene concedido. |
| `state` y `nonce` | Valores aleatorios nuevos por transacción; se validan en el callback. |
| `code_challenge_method` | `S256`; `plain` se rechaza. |
| `code_verifier` | Entre 43 y 128 caracteres; se conserva solo durante la transacción. |
| `token_endpoint_auth_method` | `none` para los clientes web; sin secreto. |
| `offline_access` y `refresh_token` | No se solicitan ni se aceptan para estos clientes. |
| Scopes de recurso simultáneos | Un solo scope de recurso por token; dos devuelven HTTP `400` con `error=invalid_request`. Pedir `offline_access` en un cliente web intergrupal devuelve `invalid_scope`. |

[`IntegrationAuthorizationTests`][integration-auth-tests] comprueba el rechazo
de combinaciones de scopes y la ausencia de claims de correo sin su concesión.

El canje se hace una sola vez en `POST /connect/token` con
`grant_type=authorization_code`, `client_id`, `code`, la misma `redirect_uri` y
el `code_verifier`. El frontend no implementa el servidor OAuth: solo inicia el
flujo, valida `state`/`nonce` con su biblioteca OIDC y usa el access token.

### URLs, scopes y audiencias

| Recurso | Audiencia exacta | Scope | Propietario |
| --- | --- | --- | --- |
| API de identidad G1 | `identity-api` | `identity.api` | G1 |
| API deportiva G2 | `deportiva-api` | `deportiva.api` | G2 |
| API de socios G3 | `socios-api` | `socios.api` | G3 |
| API de G4 | `g4-api` | `g4.api` | G4 |

Cada access token contiene **una sola audiencia**. Un token de `identity-api`
no autoriza `deportiva-api`, `socios-api` ni `g4-api`. Cada API valida firma y
JWKS, `iss`, `aud`, `exp`, `nbf`, scopes y permisos en servidor, y deniega por
defecto. Los roles no conceden permisos: `permissions` solo contiene
concesiones explícitas de la audiencia correspondiente. Si el módulo necesita
`/me`, solicita un token con `identity.api` en un flujo distinto, si el
cliente tiene ese scope registrado. Por decisión de DEV2 (2026-12-20),
`g2-web` mantiene exclusivamente `openid profile deportiva.api` y no puede
solicitar `identity.api` mientras D-019 siga pendiente; `g3-web` y `g4-web`
sí pueden solicitar `identity.api` en un flujo separado. `g4-web` puede
solicitar también `deportiva.api` y `socios.api` para la aplicación conjunta,
con un token por API; esos tokens no llevan permisos de G2 ni de G3, que los
resuelven en su propia API. En la `2.0.0` las
rutas de identidad siguen bajo `/api/v1/identity`.

### Qué hace el navegador y qué hace el backend

- **Navegador:** genera PKCE y `state`/`nonce`, redirige a autorización,
  valida la respuesta, canjea el código si es un cliente público y conserva el
  access token en memoria para llamar a su API. No guarda refresh tokens, no
  usa `localStorage` ni `sessionStorage` para credenciales y no crea cookies
  propias de token.
- **Backend del módulo:** valida el Bearer, la audiencia y los permisos; aplica
  sus propias reglas de negocio. Si el módulo usa un cliente de servicio, el
  backend obtiene el token con Client Credentials y nunca lo envía al
  navegador.
- **G1:** autentica a la persona, emite el código y los tokens, publica
  discovery/JWKS y aplica la sesión y los permisos. El selector de personas no
  es un servidor OAuth ni decide la audiencia.

La decisión BFF frente a SPA sigue abierta en [D-001][d001]. En una SPA el
token vive en memoria y se renueva con una nueva autorización, sin refresh
silencioso. En un BFF el canje y los tokens viven en el servidor y el
navegador recibe una cookie de sesión; el registro que corresponda a ese
diseño debe acordarse con G1. Los clientes de servicio no sustituyen al
cliente de inicio de sesión.

### Consentimiento, sesión, errores y logout

- El selector de personas autentica fixtures del mock. G1 comprueba la
  delegación y el consentimiento de contactos en sus propios endpoints;
  la selección de una persona no acredita ninguno de los dos.
- El selector mantiene la cookie SSO `__Host-g1.session` (`HttpOnly`, `Secure`,
  `SameSite=Lax`). Los endpoints de usuario usan además la cookie de sesión
  dedicada `__Host-g1.api-session`, vinculada a `sid`/`sub` y validada contra el
  almacén de sesiones; es independiente de la SSO y no sustituye su `sid`. Las
  escrituras con cookie requieren antiforgery. Los contratos intergrupales usan
  Bearer y no aceptan un ID token como credencial de API.
- Los tres contratos intergrupales usan `INVALID_REQUEST`, `UNAUTHENTICATED`,
  `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `NOT_FOUND`,
  `RATE_LIMITED`. Los endpoints existentes conservan `identity.*`, incluido
  `identity.internal_error`. Consulta la [nota de migración][migracion].
- `GET /connect/logout` muestra la confirmación de cierre y no revoca por sí
  solo; el `POST /connect/logout` confirmado cierra la sesión del proveedor.
  Si se envía `post_logout_redirect_uri`, debe coincidir exactamente con la URI
  registrada. `POST /api/v1/identity/logout` revoca la sesión de la API. Como no hay
  refresh tokens para los clientes web, no hay canje silencioso que revocar.
- La sesión SSO caduca tras 30 minutos sin uso (`Identity:Session:IdleTimeout`) y
  se renueva con el uso. Cuando caduque el access token, repite
  `/connect/authorize` sin `prompt`: G1 no vuelve a pedir la persona.
- Mientras la sesión SSO siga activa, `/connect/authorize` devuelve a la misma
  persona. Para elegir otra, envía `prompt=login` (o `prompt=select_account`):
  G1 muestra siempre el selector. No sustituye al logout: borrar solo la sesión
  local o llamar a `/connect/revoke` no cierra la sesión SSO.

### Seguridad del almacenamiento

El access token se mantiene solo en memoria durante la sesión de la pestaña.
No se persiste en `localStorage`, `sessionStorage`, IndexedDB ni cookies
legibles por JavaScript. Para PKCE por redirección, usa el almacén transitorio
de la biblioteca OIDC: debe conservar `state`, `nonce` y el verifier hasta el
callback y eliminarlos al completar, cancelar o caducar la transacción.
Separa ese almacén del de tokens. El callback recibe el código en la query:
exclúyela de los logs y retírala de la URL visible tras procesar el retorno.
No pongas tokens en URLs, consola ni telemetría. Las cookies de sesión de G1
son `HttpOnly` y las emite el servidor.

### Transición desde el runtime 1.0.0

| Área | Runtime histórico `1.0.0` | Runtime vigente `2.0.0` |
| --- | --- | --- |
| Cliente de ejemplo | `cli_mock_spa` | `g2-web`, `g3-web`, `g4-web` |
| Refresh | `offline_access` y refresh rotativo | Sin refresh para frontends |
| Audiencia | `identity-api` provisional | Una audiencia por token |
| Permisos | Matriz rol-permiso en el mock | Concesiones de servicio por audiencia y permisos internos de usuario por asignación directa (`UserPermissionAssignment`, D-018); implementado y cubierto por pruebas |
| Errores | Códigos `identity.*` | Códigos G1.md en los tres contratos nuevos; `identity.*` en los existentes |
| Rutas | `/api/v1/identity` | Se mantienen |

Un consumidor debe fijar la versión del documento que genera y no mezclar
clientes ni códigos de error entre `1.0.0` y `2.0.0`. Las pruebas históricas
de `cli_mock_spa`, refresh rotativo y logout con antiforgery se conservan y no
se reinterpretan como validación de los flujos intergrupales de la `2.0.0`.

### Ejemplo mínimo sin secretos

El siguiente ejemplo ilustra la configuración del navegador para `g2-web`. No
incluye secretos ni tokens reales y no sustituye a una biblioteca OIDC
probada.

```typescript
const g2Development = {
    authority: 'https://localhost:7180',
    clientId: 'g2-web',
    redirectUri: 'https://localhost:5173/auth/callback',
    postLogoutRedirectUri: 'https://localhost:5173/auth/logout-callback',
    scope: 'openid profile deportiva.api',
} as const;
```

Pasa esos valores a la biblioteca OIDC del módulo en desarrollo. Configura
`response_type=code`, PKCE S256 y canje sin autenticación de cliente.
La biblioteca comprueba `state` antes del canje y valida el ID token contra
discovery (incluidos `nonce`, `iss` y `aud=g2-web`). La API deportiva
comprueba `aud=deportiva-api` en el access token.

Para el runtime vigente genera tipos desde `openapi.v2.yaml`; conserva
`openapi.v1.yaml` solo si necesitas compatibilidad con el contrato histórico.
No mezcles tipos de ambas versiones en el mismo cliente.

### Estado en el selector de esta rama

El selector no fija un `client_id`: recibe el contexto del host en `#root` y
reenvía el identificador recibido en el POST nativo. Su código no contiene
`cli_mock_spa`, `offline_access`, `refresh_token`, `client_secret` ni
almacenamiento web de tokens. La prueba
[`ModuleClientSelectorSpecs`][module-e2e] recorre `g2-web`, `g3-web` y
`g4-web` contra el host de pruebas del selector y comprueba que el
identificador llega intacto a `/connect/authorize`, sin pedir tokens y con
almacenamiento vacío. Esa prueba **no** sustituye la verificación del registro
de clientes, el canje real ni las evidencias de aceptación de la `2.0.0`.

### Opción B: aplicaciones Azure independientes con SSO de G1

Cada módulo despliega su frontend y su backend por separado. Los frontends
usan una `Authority` común de G1, configurada por entorno
(`Identity:Authority` u `OIDC_AUTHORITY`, según el consumidor). De discovery
obtienen `issuer`, los endpoints OIDC y `jwks_uri`. Desde la red consumidora
comprueba que discovery anuncia el emisor exacto y que el `jwks_uri` publicado
es accesible por HTTPS con validación TLS, también detrás del proxy.

Cada frontend conserva su propio `client_id`. Registra `redirect_uri` y
`post_logout_redirect_uri` completos y exactos para el origen HTTPS y las
rutas efectivas de esa aplicación. Configura CORS en G1 y en cada API con los
orígenes HTTPS exactos autorizados (esquema, host y puerto), sin comodines ni
rutas en el origen. Los dominios, certificados y registros deben venir de los
propietarios del entorno.

1. En un perfil de navegador limpio, inicia sesión en la aplicación A. G1
   autentica a la persona y conserva su sesión mediante su propia cookie
   `Secure` y `HttpOnly`. A recibe un código para su cliente, valida el callback
   y canjea con su propio verifier PKCE.
2. Abre B en el mismo perfil e inicia una nueva autorización mediante
   navegación al mismo G1. Si la sesión de G1 sigue activa y la política no
   requiere interacción (por ejemplo, consentimiento), no se repite el
   inicio de sesión. B usa sus propios `state`, `nonce` y PKCE, y recibe un
   código y tokens para su cliente y recurso. El SSO se apoya en la cookie de
   G1 durante la navegación; A y B no comparten cookies de aplicación ni tokens.
3. Al salir de A, limpia su estado local e inicia logout OIDC de G1 con el
   retorno registrado de A. Completa la confirmación cuando el proveedor la
   requiera. Comprueba que una nueva autorización desde B ya no reutiliza la
   sesión de G1. Una sesión local de B o su access token ya emitido pueden
   seguir activos: verifica su comportamiento según la política de B y la
   vigencia del token, sin presumir cierre coordinado.

La [matriz DEV5 de opción B][opcion-b] recoge las pruebas pendientes del
despliegue. Esta guía no acredita SSO, CORS ni logout en Azure.

### Permisos de servicio y endpoints intergrupales

`g3-service` recibe `identity.users.verify` para `identity-api`. `g4-service` recibe
`identity.contacts.read` para `identity-api`, `deportiva.scope.read` y
`deportiva.integration.read` para `deportiva-api`, y
`socios.quota.status.read`, `socios.events.read` y
`socios.recipients.resolve` para `socios-api`. Los roles no conceden permisos
y `RolePermission` no rellena el claim `permissions`.

| Operación | Token | Respuesta |
| --- | --- | --- |
| `GET /api/v1/identity/users/{userId}/verification` | Servicio con `identity.users.verify` | `200 {userId, status}` o `404 USER_NOT_FOUND` |
| `GET /api/v1/identity/me/delegations/{subjectUserId}` | Usuario tutor con `identity-api` | `200 {subjectUserId, status, modules}` o `404 DELEGATION_NOT_FOUND` |
| `POST /api/v1/identity/contacts/lookup` | Servicio con `identity.contacts.read` | `200 {items}`; solo canales verificados y consentidos |

Los tres aplican auditoría y minimización. Contactos admite
`purpose=club-notification` y entre 1 y 100 `userIds`; más de 100 devuelve
`400 INVALID_REQUEST`.

## Runtime 2.0.0

**Estado de la rama:** el host publica Swagger y el documento OpenAPI `2.0.0` en
`/openapi/v1.json`, con `openapi.v1.yaml` conservado como histórico, y registra
sesiones, logout de la API, catálogos, OpenIddict, persistencia y los clientes
intergrupales. En Development/Testing también registra el selector, los fixtures
y `cli_mock_spa`; en Production no registra el cliente mock ni siembra fixtures.
`GET /api/v1/identity/me`, `GET /api/v1/identity/users/{userId}/summary`,
`POST /api/v1/identity/users/lookup` y los tres contratos intergrupales están
implementados y cubiertos por las pruebas de contrato y la matriz T083 vigente
**34/34** con tokens reales ([evidencia][t083-evidence]). El caso A35 cubre
`/me` con la cookie de sesión dedicada; el diseño y las decisiones pendientes
están en [`analisis-me-cookie-sid.md`][me-cookie]. Consulta la [matriz de pruebas][cobertura]
y la [validación de fase A][validacion].

## Arranque local

Desde la raíz del repositorio, con el SDK .NET `10.0.405`:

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

Fija la revisión de `openapi.v2.yaml` que consume tu módulo y la versión del
generador. Por ejemplo, con Node.js LTS, desde la raíz de tu proyecto
TypeScript, copia allí el documento normativo vigente y ejecuta:

```powershell
npx --yes openapi-typescript@7.13.0 ./openapi.v2.yaml -o ./g1-identity.d.ts
npm install --save-exact openapi-fetch@0.17.0
```

Si necesitas compatibilidad con el contrato histórico, usa `openapi.v1.yaml` de
forma explícita y no mezcles tipos de ambas versiones.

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
| Cliente del [quickstart][quickstart] | `cli_mock_spa`, cliente público fixture. Se registra en Development/Testing y **no** en Production. |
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
[D-016][d016]. En OpenAPI 2.0.0 `cookieAuth` representa la cookie de sesión
dedicada `__Host-g1.api-session` (`HttpOnly`, `Secure`, `SameSite=Lax`), y la
cookie SSO `__Host-g1.session` se documenta por separado como `ssoCookie`; la
cookie SSO no autentica por sí sola los endpoints de usuario. Las escrituras con
cookie requieren antiforgery. El ejemplo Bearer no decide BFF frente a SPA ([D-001][d001]).

### Sesión activa en `/me`, `/summary` y `/lookup`

Los tres endpoints exigen una sesión activa, no solo un JWT con firma válida.
Sin credencial, la API responde `401` con `identity.session.required`. Con la
cookie SSO sola (sin la cookie dedicada ni `sid`), o con una sesión revocada,
caducada, ajena o inexistente, responde `401` con `identity.session.invalid`. Si la sesión es
válida pero falta el permiso exigido por `/summary` o `/lookup`, responde
`403` con `identity.permission.denied`. `/me` no exige un permiso adicional.

En OpenAPI, `/me` declara `Cache-Control: no-store` en el `200`; las pruebas
de contrato verifican la cabecera en los tres endpoints. También se verificó
en `/me` con el proveedor integrado temporal `80e6e8b`. La sesión se comprueba
contra el almacén del host: un token de otro proveedor o un `sid` que no exista
en ese almacén no basta. Queda repetirlo en la composición definitiva.

### Flujo verificado y aceptación pendiente de `/me`

La [prueba con el proveedor de DEV2][e2e] recorrió en Chromium la autorización
cacheada, el POST nativo, el callback y el canje PKCE S256 (`200`). El
proveedor y el callback compartían `https://localhost:3000` en el primer
entorno temporal. Con el proveedor en el puerto `7180` y el callback en el
`3000`, esa primera composición bloqueó la navegación por la política
`form-action 'self'`. La composición temporal posterior pasó también entre
orígenes al autorizar el destino de retorno validado.

La [validación del candidato final][validacion-integrada] registra el host
`dev1/integracion-g1-2.0.0-final@3ba9b13` (código `4ed511b`), el SDK `10.0.405`,
el runtime `10.0.16` y el `/me` con Bearer real. La matriz T083 vigente es
**34/34** ([evidencia][t083-evidence]), incluida la cookie de sesión dedicada A35
([análisis][me-cookie]). Queda la aceptación formal. Para SC-001, el 2026-12-20 se
midió el recorrido desde un clon limpio en **42 s** hasta el primer `/me` `200`
([cierre DEV1][cierre-dev1]).

## Identidad, permisos y contacto

- Usa `userId` de `/api/v1/identity/me` como referencia opaca. `roles` y
  `permissions` representan los códigos efectivos; no son el catálogo ni
  la matriz completa. Los claims del JWT son una fotografía al emitirlo.
  En el JWT, lee `roles`, que siempre es una lista. `role` se mantiene en el
  access token solo por compatibilidad.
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
- Según [D-017][d017], `/me` expone el correo propio. `GET /connect/userinfo` y
  `POST /connect/userinfo` devuelven los mismos claims del usuario autenticado:
  `sub`, `name` cuando corresponda y, con el scope `email` concedido, `email`
  y `email_verified` como booleano JSON. No devuelven `roles` y no hay scope
  `phone`. Para POST, envía el Bearer por cabecera y un formulario vacío
  `application/x-www-form-urlencoded`.
  Los resúmenes de terceros no incluyen correo, teléfono ni datos del tutor.
  En la 2.0.0, el cliente de servicio autorizado de G4 obtiene únicamente los
  canales verificados y consentidos mediante `/api/v1/identity/contacts/lookup`.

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
estado y el `Content-Type` de cada respuesta. Para GET y POST de
`/connect/userinfo`, el `401` lleva `WWW-Authenticate: Bearer` y **no tiene
cuerpo**; el `429` remite al problema común. [`TokenValidationTests`][token-validation-tests]
contrasta ambos métodos con el contrato, incluida la respuesta `401`.
Usa `X-Correlation-ID` y `traceId` cuando estén disponibles para diagnóstico;
respeta `Cache-Control: no-store` y no intentes leer JSON de un `401` de
UserInfo, un `204` o el `200` vacío de `/connect/revoke`.

## Logout, revocación y expiración

- `POST /api/v1/identity/logout` revoca la sesión actual y sus refresh
  tokens. Para otras sesiones propias, usa
  `DELETE /api/v1/identity/sessions/{sessionId}` o envía
  `{"keepCurrentSession":true}` a `POST /api/v1/identity/sessions/revoke-all`
  para conservar la actual. La API devuelve `204` en éxito.
- `GET /connect/logout` muestra el formulario de confirmación y no revoca por
  sí solo; `POST /connect/logout` con el contexto confirmado cierra la sesión
  del proveedor OIDC y elimina sus cookies. Si envías
  `post_logout_redirect_uri`, debe coincidir exactamente con una URI
  registrada. `POST /connect/revoke` revoca un token mediante RFC 7009; su
  `200` vacío tampoco distingue un token ya inválido.
- En G1, la revocación de la sesión o del refresh surte efecto en la
  siguiente validación: tras el logout, `/me`, `/summary` y `/lookup` rechazan
  la sesión con `401 identity.session.invalid`, y el refresh revocado no puede
  volver a canjearse. Las pruebas de contrato y la validación controlada del
  2026-12-21 lo comprobaron con sesiones emitidas por el proveedor integrado.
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

## Validación y revisión de la guía

- **Revisión contractual DEV1 (2026-12-21):** la guía, el CHANGELOG y
  `openapi.v2.yaml` se contrastaron con `MIGRATION-v2.md`; se revisaron
  clientes, PKCE, audiencias, permisos explícitos, errores, logout con
  confirmación y almacenamiento. El quickstart controlado completó SC-001 y
  las secciones 5–9 y 17; el detalle está en
  [`cierre-final-g1-2.0.0.md`](./cierre-final-g1-2.0.0.md).
- **DEV1/DEV5:** T052, T053, T054, T057, T061, T062, T070, T072 y T092
  quedaron cubiertas con la suite final (ContractTests 480/479/1, E2E
  Chromium/Firefox 28/22/6/0, OAuth 6/6 por navegador, T061 p95 3.652 ms).
- **G2, G3 o G4:** la validación externa con consumidores reales y despliegue
  en Azure sigue fuera de esta guía; no se declara conformidad externa.
- **2.0.0 vigente en runtime:** publicada en `/openapi/v1.json` con los cinco
  clientes, la emisión y los tres endpoints intergrupales; T083 **34/34** es
  evidencia técnica y no acredita aceptación externa de los grupos
  consumidores.
- **T056:** las ejecuciones programadas existentes en `main` corresponden a
  `main@dac8e40`; no existe una ejecución programada de esta rama/PR y no se
  declara superada por ello.

[openapi]: ../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml
[openapi2]: ../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
[g1-v11]: G1.md
[migracion]: ../../specs/001-g1-identidad-contrato-mock/contracts/MIGRATION-v2.md
[tasks-v2]: ../../specs/001-g1-identidad-contrato-mock/tasks.md
[cierre-dev1]: ./cierre-dev1-t093-t064-t065.md
[pr27]: https://github.com/adrianpascualdev/DCU/pull/27
[module-e2e]: ../../tests/G1.Identity.E2E/ModuleClientSelectorSpecs.cs
[integration-auth-tests]: ../../tests/G1.Identity.ContractTests/IntegrationAuthorizationTests.cs
[token-validation-tests]: ../../tests/G1.Identity.ContractTests/TokenValidationTests.cs
[oauth-composicion]: https://github.com/adrianpascualdev/DCU/blob/ff8c1621df111244301a35611f5466849382bf12/docs/g1/integracion-oauth-intergrupal.md#clientes-de-navegador
[opcion-b]: validacion-dev5.md#opción-b-aceptación-en-azure
[contrato]: ../../specs/001-g1-identidad-contrato-mock/contracts/README.md
[changelog]: CHANGELOG-contrato.md
[cobertura]: ../../tests/G1.Identity.ContractTests/README.md
[adr2]: ../decisions/ADR-0002-inmemory-persistencia-academica.md
[quickstart]: ../../specs/001-g1-identidad-contrato-mock/quickstart.md
[selector]: ../../src/G1.Identity.Mock.Ui/README.md
[e2e]: ../../tests/G1.Identity.E2E/README.md#flujo-oauth-con-proveedor-externo-t053t070
[validacion]: validacion-fase-a.md
[validacion-integrada]: validacion-integracion-final.md
[validacion-dev5]: validacion-dev5.md
[t083-evidence]: evidencias/t083-34-34.txt
[me-cookie]: analisis-me-cookie-sid.md
[spec]: ../../specs/001-g1-identidad-contrato-mock/spec.md#55-superficie-del-contrato
[d001]: ../decisions/pending-decisions.md#d-001-bff-con-cookies-o-spa-pública-con-tokens
[d003]: ../decisions/pending-decisions.md#d-003-ámbitos-de-rol-y-propiedad-de-los-ámbitos
[d004]: ../decisions/pending-decisions.md#d-004-duración-de-tokens-refresco-y-sesión
[d005]: ../decisions/pending-decisions.md#d-005-estrategia-de-revocación
[d016]: ../decisions/pending-decisions.md#d-016-audiencias-definitivas-por-api
[d017]: ../decisions/pending-decisions.md#d-017-fuente-de-datos-de-contacto-para-g4
