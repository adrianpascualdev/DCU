# Migración del contrato G1: 1.0.0 → 2.0.0

- **Origen normativo**: [`docs/g1/G1.md`](../../../docs/g1/G1.md), versión 1.1 del 2 de diciembre de 2026.
- **Contrato histórico**: [`openapi.v1.yaml`](./openapi.v1.yaml), `info.version=1.0.0`.
- **Contrato vigente**: [`openapi.v2.yaml`](./openapi.v2.yaml), `info.version=2.0.0`.
- **Estado**: el runtime de referencia publica el contrato 2.0.0 en `/openapi/v1.json`; `openapi.v1.yaml` se conserva como histórico 1.0.0. La publicación técnica no declara cerradas las conformidades formales de tareas y decisiones.
- **Rutas**: se mantienen en `/api/v1/identity` porque G1.md las fija expresamente. La versión `2.0.0` es la del documento OpenAPI, no la de la ruta.

## Por qué es una versión mayor

La 2.0.0 no es solo aditiva: cambia el modelo de clientes, la audiencia de los tokens, el modelo de permisos y añade códigos de error para los contratos intergrupales. Un consumidor de la 1.0.0 que no actualice su configuración puede dejar de recibir tokens válidos o interpretar mal el error de un endpoint nuevo. Por eso se publica como `2.0.0` y no como un cambio compatible dentro de `1.x`.

## Cambios incompatibles

| Área | 1.0.0 | 2.0.0 propuesta | Impacto |
| --- | --- | --- | --- |
| Clientes web | `cli_mock_spa` como cliente de desarrollo | `g2-web`, `g3-web`, `g4-web` públicos con PKCE S256 y `token_endpoint_auth_method=none` | Cada frontend usa su propio `client_id`; no se comparte shell |
| Clientes de servicio | No definidos en el contrato | `g3-service` y `g4-service` confidenciales con Client Credentials | Los secretos viven en el gestor del entorno, nunca en navegador ni repositorio |
| `cli_mock_spa` | Cliente principal del mock | Fixture interno separado, solo `Development`/`Testing` | No es un cliente intergrupal; no debe usarse en G2/G3/G4 |
| Refresh tokens | `offline_access` y `refresh_token` disponibles | Deshabilitados; no se emiten refresh tokens a frontends | Los consumidores deben renovar mediante un nuevo flujo interactivo; no hay canje silencioso |
| Audiencias | `identity-api` provisional | `identity-api`, `deportiva-api`, `socios-api`, `g4-api`; una sola audiencia por access token | Cada API valida su audiencia y rechaza las demás |
| Scopes | `identity.api` y scopes OIDC | `identity.api`, `deportiva.api`, `socios.api`, `g4.api`, un scope de recurso por token. `g2-web` solo usa `openid profile deportiva.api` sin `identity.api` mientras D-019 siga pendiente; `g4-web` admite además `deportiva.api` y `socios.api` en tokens separados; `g3-web` y `g4-web` no declaran `email` | Pedir dos scopes de recurso devuelve `invalid_request`; `g2-web` no puede solicitar `identity.api`; `email` y `email_verified` solo se emiten con el scope `email` concedido y `/connect/userinfo` devuelve `email_verified` como booleano JSON |
| Permisos | Matriz rol-permiso rellenaba `permissions` | Los roles no conceden permisos; `RolePermission` no se usa para el claim intergrupal | Los permisos son concesiones explícitas por audiencia |
| Permisos de servicio | No definidos | `g3-service` e `g4-service` reciben solo los permisos de G1.md | No se emiten permisos de otra audiencia |
| Códigos de error | `identity.*` en toda la API | Los endpoints existentes **conservan `identity.*`**; los tres contratos intergrupales usan `INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `RATE_LIMITED` | Solo los consumidores de los tres endpoints nuevos deben usar la nueva familia; los existentes no cambian |
| Catálogo de permisos | Incluía `identity.admin` | Se retira `identity.admin`; se añaden `identity.users.verify` e `identity.contacts.read` | `identity.admin` no aparece en G1.md, estaba reservado y no habilitaba ningún endpoint |
| Catálogo de roles | 10 roles sin campos de propietario | Se conserva el esquema de la 1.0.0 (`code`, `label`, `description`, `assignable`); la distinción común/módulo se documenta en prosa | G1.md no define `kind` ni `ownerModule`; no se añaden campos no respaldados |
| Personas del mock | Roles, permisos y estado | Añaden `verificationStatus`, `channels` y `delegations` para probar los contratos intergrupales | Solo afecta a fixtures de desarrollo/pruebas |
| Cookie de sesión | `cookieAuth` con `name: __Host-g1.session` | `cookieAuth` representa la cookie dedicada `__Host-g1.api-session`; la cookie SSO `__Host-g1.session` se documenta separada como `ssoCookie` | Cambio incompatible de nombre de cookie en el esquema `cookieAuth`; los consumidores deben leer `__Host-g1.api-session` para endpoints de usuario. No se debilita la validación ni se cierra D-001; `openapi.v1.yaml` se conserva |
| Contacto de terceros | No existía endpoint | `POST /api/v1/identity/contacts/lookup` para G4, solo canales verificados y consentidos | Cambia la decisión D-017: G1 pasa a ser fuente de contactos consentidos |

## Cambios aditivos

- `GET /connect/logout` documenta la respuesta `200 text/html` del formulario de confirmación que ya devolvía el runtime; el POST confirmado mantiene `302`/`204` y el GET no revoca sesión por sí solo. La corrección no añade una incompatibilidad detectada por `oasdiff` (la lista estricta de seis diferencias se conserva).
- `GET /api/v1/identity/users/{userId}/verification` (G3).
- `GET /api/v1/identity/me/delegations/{subjectUserId}` (G2 y G3).
- `POST /api/v1/identity/contacts/lookup` (G4).
- Permisos de servicio y sus audiencias, publicados en `x-service-permissions`.
- Registro de clientes en `x-oauth-clients` y matriz de audiencias en `x-audiences`.

## Códigos de error: alcance y equivalencia

G1.md enumera los errores de los **contratos intergrupales**, no de toda la API histórica. Por eso la 2.0.0 no renombra los errores de los endpoints existentes.

| Contexto | Códigos |
| --- | --- |
| Endpoints existentes (`/me`, `/summary`, `/lookup`, sesiones, logout, catálogos) | `identity.session.required`, `identity.session.invalid`, `identity.permission.denied`, `identity.user.not_found`, `identity.request.invalid`, `identity.rate_limited`, `identity.internal_error` |
| Tres contratos intergrupales | `INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `RATE_LIMITED`; `NOT_FOUND` queda disponible como código común de G1.md |
| Errores OAuth `/connect/*` | Formato estándar (`invalid_request`, `invalid_grant`, etc.) |

Equivalencia informativa para quien compare ambos contextos:

| 1.0.0 | Código G1.md equivalente | HTTP |
| --- | --- | --- |
| `identity.session.required` | `UNAUTHENTICATED` | 401 |
| `identity.session.invalid` | `UNAUTHENTICATED` | 401 |
| `identity.permission.denied` | `FORBIDDEN` | 403 |
| `identity.user.not_found` | `USER_NOT_FOUND`/`NOT_FOUND` | 404 |
| `identity.request.invalid` | `INVALID_REQUEST` | 400 |
| `identity.rate_limited` | `RATE_LIMITED` | 429 |
| `identity.internal_error` | — (G1.md no lo enumera) | 500 |

`INTERNAL_ERROR` no se publica: G1.md no lo enumera y los endpoints existentes mantienen `identity.internal_error`. Los tres contratos nuevos solo documentan los códigos que G1.md establece.

## Revisión dirigida de decisiones

| Decisión | Contraste con G1.md | Resultado |
| --- | --- | --- |
| Retirar `identity.admin` | G1.md no menciona `identity.admin`; solo establece permisos de servicio y deja el modelo interno de usuario a DEV2/DEV3/DEV4 (D-018). El permiso estaba reservado y no habilitaba ningún endpoint. | **Se mantiene la retirada** del catálogo 2.0.0; no se reasigna a ningún rol. |
| Campos `kind` y `ownerModule` | G1.md distingue roles comunes y de módulo, pero no define esos campos. | **Se eliminan** del esquema y de los ejemplos. La distinción queda en prosa; el esquema conserva `code`, `label`, `description` y `assignable`. |
| Código `INTERNAL_ERROR` | G1.md no enumera un código 500. | **Se elimina** de la 2.0.0. Los endpoints existentes conservan `identity.internal_error`; los nuevos no prometen un código no acordado. |
| Cambiar códigos en endpoints existentes | G1.md fija los códigos de los contratos intergrupales, no de los endpoints históricos. | **Se corrige**: los endpoints existentes conservan `identity.*`; solo los tres nuevos usan los códigos de G1.md. |
| Restringir `client_id` a clientes registrados | G1.md exige un cliente independiente por aplicación y no compartir `client_id`. | **Se mantiene**: el enum impide clientes no acordados; `cli_mock_spa` queda descrito como fixture interno. |
| Retirar `refresh_token` y `offline_access` | G1.md deshabilita `offline_access` en la primera versión y no emite refresh a frontends. | **Se mantiene**: se retiran del grant y de la petición de token de los clientes intergrupales. |

## Resultado de `oasdiff`

Comando ejecutado:

```bash
oasdiff breaking \
  specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml \
  specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
```

Resultado actualizado: **6 diferencias** detectables por la herramienta (5 incompatibilidades aprobadas de la migración y 1 corrección de contrato/runtime previa a publicar la 2.0.0). La corrección adicional afecta a la descripción del error 401 de UserInfo; no cambia el runtime ni modifica el contrato histórico v1.

| Regla | Cambio | Base en G1.md | Valoración |
| --- | --- | --- | --- |
| `request-parameter-became-enum` | `client_id` de `/connect/authorize` restringido a los clientes registrados | «Hay un cliente independiente por aplicación de módulo. No se comparte el `client_id` de un shell entre módulos.» | Intencionado: impide clientes no acordados; `cli_mock_spa` queda como fixture interno |
| `request-property-enum-value-removed` | Se retira `refresh_token` de `grant_type` | «`offline_access` queda deshabilitado en la primera versión. No se emiten refresh tokens a los frontends.» | Intencionado: los clientes intergrupales no renuevan con refresh |
| `request-property-enum-value-removed` | Se retira `refresh_token` de `token_type_hint` en `/connect/revoke` | La misma regla anterior: no hay refresh tokens que revocar en los clientes intergrupales | Intencionado: se evita documentar una capacidad que el acuerdo no concede |
| `request-property-removed` | Se retira el campo `refresh_token` de la petición de token | La misma regla anterior | Intencionado: la petición de token no acepta refresh |
| `api-security-component-api-key-name-changed` | El esquema `cookieAuth` cambia de `name: __Host-g1.session` a `name: __Host-g1.api-session` | Decisión DEV2 del 2026-12-20: `cookieAuth` representa la cookie dedicada de la API; la cookie SSO se documenta separada como `ssoCookie` | Intencionado: el contrato 1.0.0 se conserva sin cambios; los consumidores de la 2.0.0 deben leer la cookie dedicada para endpoints de usuario |
| `response-media-type-removed` | UserInfo GET 401 deja de anunciar `application/problem+json`; el runtime responde sin cuerpo y con `WWW-Authenticate: Bearer` | Comprobación HTTP de DEV2 en el host actual: GET y POST con bearer inválido devuelven 401, cabecera Bearer y cuerpo vacío | Corrección contractual previa a la publicación: se retira la promesa de un cuerpo ProblemDetails que el runtime no emite. `openapi.v1.yaml` permanece intacto; no se cambia comportamiento HTTP |

Los cinco cambios anteriores son las incompatibilidades intencionadas de la versión mayor. Esta sexta diferencia es una corrección de contrato v2 frente al comportamiento real, no una nueva incompatibilidad de la API desplegada. `scripts/check-openapi-2.0.sh` espera las seis diferencias y falla ante cualquier otra.

`oasdiff` **no detecta** los cambios semánticos de audiencia, permisos, clientes ni códigos de error, porque el documento 1.0.0 no los modelaba como esquemas. Por eso esta nota de migración es normativa y acompaña al diff automático.

## Pasos para consumidores

1. Registrar el `client_id` que corresponda (`g2-web`, `g3-web`, `g4-web`) y usar PKCE S256. No usar `cli_mock_spa`.
2. Solicitar un único scope de recurso: `deportiva.api`, `socios.api`, `g4.api` o `identity.api`.
3. Validar `iss`, `aud` esperada, firma RS256 con JWKS, `exp`, `nbf`, scopes y permisos. Rechazar el ID token como bearer de API.
4. Dejar de depender de refresh tokens y de `offline_access`.
5. Mantener el mapeo `identity.*` en los endpoints existentes. Solo los tres contratos intergrupales usan los códigos de G1.md (`INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `RATE_LIMITED`).
6. Para servicio, obtener el token con Client Credentials y el secreto desde configuración externa; no enviarlo nunca al navegador.
7. Para contactos, enviar `purpose=club-notification` y entre 1 y 100 `userIds`; no conservar copias locales.

## Verificación

- Redocly: `openapi.v2.yaml` válido, con los avisos estructurales preexistentes y el aviso documentado de `ssoCookie`; `openapi.v1.yaml` histórico sigue válido.
- `oasdiff`: 6 diferencias conocidas (las cinco incompatibilidades intencionadas y la corrección pre-publicación del 401 de UserInfo); el control estricto exige exactamente estas seis y falla ante cualquier otra.
- `scripts/export-openapi.sh all` comprueba el bundle 2.0.0, la copia incrustada, el documento servido en `/openapi/v1.json`, Swagger UI, ETag/304, CSP y la validez del histórico 1.0.0.
- Las pruebas HTTP de contrato comparan el documento servido con `openapi.v2.yaml` y comprueban que sus 23 operaciones están enrutadas en el host real; las 19 operaciones de v1 mantienen correspondencia por método y ruta.
- La publicación técnica de la 2.0.0 no sustituye las conformidades formales, la aceptación de T083/T093 ni el cierre de decisiones abiertas.
