# Migración del contrato G1: 1.0.0 → 2.0.0 (propuesta)

- **Origen normativo**: [`docs/g1/G1.md`](../../../docs/g1/G1.md), versión 1.1 del 2 de diciembre de 2026.
- **Contrato histórico**: [`openapi.v1.yaml`](./openapi.v1.yaml), `info.version=1.0.0`.
- **Contrato propuesto**: [`openapi.v2.yaml`](./openapi.v2.yaml), `info.version=2.0.0`.
- **Estado**: propuesta contractual. La implementación de referencia de esta rama sigue sirviendo el contrato 1.0.0 hasta completar T073–T093. No se declara cumplida por el runtime.
- **Rutas**: se mantienen en `/api/v1/identity` porque G1.md las fija expresamente. La versión `2.0.0` es la del documento OpenAPI, no la de la ruta.

## Por qué es una versión mayor

La 2.0.0 no es solo aditiva: cambia el modelo de clientes, la audiencia de los tokens, el modelo de permisos y los códigos de error. Un consumidor de la 1.0.0 que no actualice su configuración puede dejar de recibir tokens válidos o interpretar mal un error. Por eso se publica como `2.0.0` y no como un cambio compatible dentro de `1.x`.

## Cambios incompatibles

| Área | 1.0.0 | 2.0.0 propuesta | Impacto |
| --- | --- | --- | --- |
| Clientes web | `cli_mock_spa` como cliente de desarrollo | `g2-web`, `g3-web`, `g4-web` públicos con PKCE S256 y `token_endpoint_auth_method=none` | Cada frontend usa su propio `client_id`; no se comparte shell |
| Clientes de servicio | No definidos en el contrato | `g3-service` y `g4-service` confidenciales con Client Credentials | Los secretos viven en el gestor del entorno, nunca en navegador ni repositorio |
| `cli_mock_spa` | Cliente principal del mock | Fixture interno separado, solo `Development`/`Testing` | No es un cliente intergrupal; no debe usarse en G2/G3/G4 |
| Refresh tokens | `offline_access` y `refresh_token` disponibles | Deshabilitados; no se emiten refresh tokens a frontends | Los consumidores deben renovar mediante un nuevo flujo interactivo; no hay canje silencioso |
| Audiencias | `identity-api` provisional | `identity-api`, `deportiva-api`, `socios-api`, `g4-api`; una sola audiencia por access token | Cada API valida su audiencia y rechaza las demás |
| Scopes | `identity.api` y scopes OIDC | `identity.api`, `deportiva.api`, `socios.api`, `g4.api`, un scope de recurso por token | Pedir dos scopes de recurso devuelve `invalid_scope` |
| Permisos | Matriz rol-permiso rellenaba `permissions` | Los roles no conceden permisos; `RolePermission` no se usa para el claim intergrupal | Los permisos son concesiones explícitas por audiencia |
| Permisos de servicio | No definidos | `g3-service` e `g4-service` reciben solo los permisos de G1.md | No se emiten permisos de otra audiencia |
| Códigos de error | `identity.session.required`, `identity.permission.denied`, etc. | `INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `NOT_FOUND`, `RATE_LIMITED`, `INTERNAL_ERROR` | Los clientes deben actualizar el mapeo de errores; los estados HTTP no cambian |
| Catálogo de permisos | Incluía `identity.admin` | Se retira `identity.admin`; se añaden `identity.users.verify` e `identity.contacts.read` | `identity.admin` estaba reservado y no habilitaba ningún endpoint |
| Catálogo de roles | 10 roles sin distinción de propietario | Roles comunes y de módulo con `kind` y `ownerModule`; se conserva `assignable` | Los roles siguen sin conceder permisos por sí solos |
| Personas del mock | Roles, permisos y estado | Añaden `verificationStatus`, `channels` y `delegations` para probar los contratos intergrupales | Solo afecta a fixtures de desarrollo/pruebas |
| Cookie de sesión | `cookieAuth` admitida | Se conserva para los endpoints de usuario existentes; los contratos intergrupales usan Bearer | No se debilita la validación de sesión ni se cierra D-001 |
| Contacto de terceros | No existía endpoint | `POST /api/v1/identity/contacts/lookup` para G4, solo canales verificados y consentidos | Cambia la decisión D-017: G1 pasa a ser fuente de contactos consentidos |

## Cambios aditivos

- `GET /api/v1/identity/users/{userId}/verification` (G3).
- `GET /api/v1/identity/me/delegations/{subjectUserId}` (G2 y G3).
- `POST /api/v1/identity/contacts/lookup` (G4).
- Permisos de servicio y sus audiencias, publicados en `x-service-permissions`.
- Registro de clientes en `x-oauth-clients` y matriz de audiencias en `x-audiences`.

## Códigos de error: equivalencia

| 1.0.0 | 2.0.0 | HTTP |
| --- | --- | --- |
| `identity.session.required` | `UNAUTHENTICATED` | 401 |
| `identity.session.invalid` | `UNAUTHENTICATED` | 401 |
| `identity.permission.denied` | `FORBIDDEN` | 403 |
| `identity.user.not_found` | `USER_NOT_FOUND` o `NOT_FOUND` según el recurso | 404 |
| `identity.request.invalid` | `INVALID_REQUEST` | 400 |
| `identity.rate_limited` | `RATE_LIMITED` | 429 |
| `identity.internal_error` | `INTERNAL_ERROR` | 500 |
| — | `DELEGATION_NOT_FOUND` | 404 |

La 2.0.0 usa una única familia de códigos para toda la API. La 1.0.0 conserva sus códigos con prefijo `identity.*` como referencia histórica. Mientras el runtime siga en 1.0.0, devolverá los códigos antiguos: los consumidores no deben asumir que la 2.0.0 ya está desplegada.

## Resultado de `oasdiff`

Comando ejecutado:

```bash
oasdiff breaking \
  specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml \
  specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
```

Resultado: **4 cambios** detectables por la herramienta (3 errores y 1 aviso).

| Regla | Cambio | Valoración |
| --- | --- | --- |
| `request-parameter-became-enum` | `client_id` de `/connect/authorize` restringido a los clientes registrados | Intencionado: impide clientes no acordados |
| `request-property-enum-value-removed` | Se retira `refresh_token` de `grant_type` | Intencionado: G1.md deshabilita `offline_access` |
| `request-property-enum-value-removed` | Se retira `refresh_token` de `token_type_hint` en `/connect/revoke` | Intencionado: no hay refresh tokens |
| `request-property-removed` | Se retira el campo `refresh_token` de la petición de token | Intencionado: no hay refresh tokens |

`oasdiff` **no detecta** los cambios semánticos de audiencia, permisos, clientes ni códigos de error, porque el documento 1.0.0 no los modelaba como esquemas. Por eso esta nota de migración es normativa y acompaña al diff automático.

## Pasos para consumidores

1. Registrar el `client_id` que corresponda (`g2-web`, `g3-web`, `g4-web`) y usar PKCE S256. No usar `cli_mock_spa`.
2. Solicitar un único scope de recurso: `deportiva.api`, `socios.api`, `g4.api` o `identity.api`.
3. Validar `iss`, `aud` esperada, firma RS256 con JWKS, `exp`, `nbf`, scopes y permisos. Rechazar el ID token como bearer de API.
4. Dejar de depender de refresh tokens y de `offline_access`.
5. Actualizar el mapeo de errores a los códigos de la 2.0.0.
6. Para servicio, obtener el token con Client Credentials y el secreto desde configuración externa; no enviarlo nunca al navegador.
7. Para contactos, enviar `purpose=club-notification` y entre 1 y 100 `userIds`; no conservar copias locales.

## Verificación

- Redocly: `openapi.v2.yaml` válido, con los mismos avisos estructurales que la 1.0.0.
- `oasdiff`: los 4 cambios anteriores, todos intencionados y documentados.
- Las pruebas de contrato y E2E de esta rama siguen validando la 1.0.0 y no se han debilitado.
- La implementación de la 2.0.0 queda repartida en T073–T093 y no se declara terminada en esta PR.
