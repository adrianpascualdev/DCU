# Contrato de identidad G1 — versión 2.0.0

- **Propietario**: equipo G1 (Infraestructura).
- **Consumidores**: G2 (Gestión Deportiva), G3 (Socios y Cuotas) y G4 (Comunicaciones y Equipaciones).
- **Base normativa**: acuerdo de integración [`docs/g1/G1.md`](../../../docs/g1/G1.md), versión 1.1 del 2 de diciembre de 2026. Si el contrato y el acuerdo no coinciden, manda el acuerdo y se corrige el contrato.
- **Estado**: **contrato vigente 2.0.0**. El runtime de referencia publica [`openapi.v2.yaml`](./openapi.v2.yaml) en `/openapi/v1.json` y Swagger UI; la publicación técnica no sustituye las conformidades formales ni el cierre de tareas.
- **Documento normativo vigente**: [`openapi.v2.yaml`](./openapi.v2.yaml), OpenAPI 3.1.
- **Contrato histórico**: [`openapi.v1.yaml`](./openapi.v1.yaml), `info.version=1.0.0`, conservado sin cambios para trazabilidad.
- **Migración**: [`MIGRATION-v2.md`](./MIGRATION-v2.md).
- **Guía de consumo**: [`docs/g1/guia-consumo-identidad.md`](../../../docs/g1/guia-consumo-identidad.md).
- **Cambios**: [`docs/g1/CHANGELOG-contrato.md`](../../../docs/g1/CHANGELOG-contrato.md).

## 1. Qué cubre

1. La superficie OIDC/OAuth: descubrimiento, JWKS, autorización, token, userinfo, revocación y logout.
2. Los contratos intergrupales del acuerdo: verificación de identidad (G3), delegación de tutoría (G2 y G3) y contactos consentidos (G4).
3. Endpoints de uso interno de G1: `/me`, resumen y lote de usuarios, sesiones, logout y catálogos.
4. Endpoints exclusivos de desarrollo: personas y reset del mock.

## 2. Clientes

| Cliente | Tipo | Flujo | Callback | Retorno post-logout |
| --- | --- | --- | --- | --- |
| `g2-web` | Público | Authorization Code + PKCE S256 | `https://localhost:5173/auth/callback` | `https://localhost:5173/auth/logout-callback` |
| `g3-web` | Público | Authorization Code + PKCE S256 | ídem | ídem |
| `g4-web` | Público | Authorization Code + PKCE S256 | ídem | ídem |
| `g3-service` | Confidencial | Client Credentials | — | — |
| `g4-service` | Confidencial | Client Credentials | — | — |

Los clientes web usan `token_endpoint_auth_method=none`, no tienen secreto y no reciben refresh tokens. Las URI son exactas, sin comodines ni parámetros añadidos. Los tres frontends se ejecutan por separado durante el desarrollo.

`cli_mock_spa` se conserva como **fixture interno** del mock (solo `Development`/`Testing`) para las pruebas E2E existentes. **No es un cliente web intergrupal** y no debe usarse como cliente de G2, G3 o G4.

## 3. Audiencias, scopes y permisos

| Recurso | Audiencia | Scope |
| --- | --- | --- |
| API de identidad G1 | `identity-api` | `identity.api` |
| API deportiva G2 | `deportiva-api` | `deportiva.api` |
| API de socios G3 | `socios-api` | `socios.api` |
| API de G4 | `g4-api` | `g4.api` |

- Cada access token tiene **una sola audiencia**: la del único scope de recurso pedido. Pedir dos scopes de recurso devuelve `invalid_request`.
- Scopes OIDC: `openid profile`; `email` solo si una función lo necesita. `offline_access` está deshabilitado en la primera versión: no se emiten refresh tokens a los frontends.
- `permissions` son concesiones explícitas, no se deducen de los roles, y cada token solo lleva las de su audiencia.

| Cliente de servicio | Audiencia | Permisos |
| --- | --- | --- |
| `g3-service` | `identity-api` | `identity.users.verify` |
| `g4-service` | `identity-api` | `identity.contacts.read` |
| `g4-service` | `deportiva-api` | `deportiva.scope.read`, `deportiva.integration.read` |
| `g4-service` | `socios-api` | `socios.quota.status.read`, `socios.events.read`, `socios.recipients.resolve` |

Roles comunes del acuerdo: `club_admin`, `coach`, `player`, `tutor`, `member`, `sponsor`, `supporter`. G1 serializa también roles de módulo cuando su propietario los asigna: `sports_manager` (G2), `kit_staff` y `communications_staff` (G4). **Ningún rol concede permisos por sí solo.** `RolePermission` puede seguir existiendo para la autorización interna de G1, pero **no se usa para rellenar el claim `permissions` de los tokens intergrupales**.

G1.md distingue roles comunes y de módulo, pero **no define los campos `kind` ni `ownerModule`**. La 2.0.0 no los añade al esquema: la distinción se documenta aquí y en la especificación, y el catálogo conserva los campos estables de la 1.0.0 (`code`, `label`, `description`, `assignable`).

Los permisos internos de usuario de G1 se asignan de forma explícita mediante el modelo que coordinen DEV2, DEV3 y DEV4 (D-018). No se presupone en esta versión.

## 4. Contratos intergrupales

| Operación | Token | Respuesta |
| --- | --- | --- |
| `GET /api/v1/identity/users/{userId}/verification` | Servicio con `identity.users.verify` | `200 {userId, status: active\|inactive}`, `404 USER_NOT_FOUND` |
| `GET /api/v1/identity/me/delegations/{subjectUserId}` | Usuario (tutor), audiencia `identity-api` | `200 {subjectUserId, status: active, modules}`, `404 DELEGATION_NOT_FOUND` |
| `POST /api/v1/identity/contacts/lookup` | Servicio con `identity.contacts.read` | `200 {items: [{userId, channels}]}`; solo canales verificados y consentidos |

- **Verificación**: no devuelve perfil ni contacto. G3 crea la membresía solo con `status=active`; un `401`, `403`, `5xx` o fallo de red no se interpreta como verificación exitosa.
- **Delegación**: el actor es siempre el `sub` del token; no se acepta `guardianUserId` del cliente. El rol `tutor` por sí solo no concede acceso: G2/G3 aplican sus propios permisos y ámbitos.
- **Contactos**: `purpose=club-notification`, entre 1 y 100 `userIds`. Solo se devuelven canales verificados y consentidos; una persona sin canal autorizado no aparece en `items`. G4 no conserva copias.

Las tres operaciones quedan auditadas y aplican minimización de datos. Los detalles de campos, límites y errores están en `openapi.v2.yaml`.

## 5. Tokens de servicio y sesiones de usuario

- Los **tokens de servicio** se obtienen con Client Credentials, tienen `sub=client_id`, una audiencia, scopes y permisos de servicio, y **no llevan `sid` ni roles de persona**. No se les exige una sesión de usuario.
- Los **tokens de usuario** se obtienen con Authorization Code + PKCE, llevan `sub=userId`, `sid`, roles y permisos explícitos de usuario.
- Un token de servicio no se acepta en endpoints de usuario (`/me`, sesiones, delegación): responde `403 identity.permission.denied` en la API existente y `403 FORBIDDEN` en los contratos intergrupales. Un token de usuario no se acepta donde se exige permiso de servicio.
- La validación de sesión existente no se debilita: los endpoints de usuario siguen comprobando la sesión y la cookie/Bearer configurados.

## 6. Errores

`application/problem+json` con `type`, `title`, `status`, `detail`, `instance`, `code` y `traceId` (más `errors` cuando es seguro exponerlos).

**Endpoints existentes de la 1.0.0** (se conservan sin cambio):

| `code` | HTTP | Cuándo |
| --- | --- | --- |
| `identity.session.required` | 401 | No se ha enviado credencial. |
| `identity.session.invalid` | 401 | Credencial caducada, revocada o inválida. |
| `identity.permission.denied` | 403 | Identidad válida sin permiso suficiente. |
| `identity.user.not_found` | 404 | Usuario inexistente o no visible. |
| `identity.request.invalid` | 400 | Petición mal formada. |
| `identity.rate_limited` | 429 | Límite superado; ver `Retry-After`. |
| `identity.internal_error` | 500 | Error no expuesto. |

**Contratos intergrupales nuevos** (códigos exactos de G1.md v1.1):

| `code` | HTTP | Cuándo |
| --- | --- | --- |
| `INVALID_REQUEST` | 400 | Petición mal formada. |
| `UNAUTHENTICATED` | 401 | Token ausente, caducado, revocado, con firma o audiencia incorrectas. |
| `FORBIDDEN` | 403 | Token válido sin el permiso necesario, o de servicio donde se exige uno de usuario. |
| `USER_NOT_FOUND` | 404 | La identidad no existe. |
| `DELEGATION_NOT_FOUND` | 404 | No hay delegación activa. |
| `NOT_FOUND` | 404 | Otro recurso inexistente en un contrato intergrupal. |
| `RATE_LIMITED` | 429 | Límite superado; ver `Retry-After`. |

Los errores OAuth de `/connect/*` usan el formato estándar (`invalid_request`, `invalid_client`, `invalid_grant`, `unauthorized_client`, `unsupported_grant_type`, `invalid_scope`, `access_denied`).

**Decisión sobre el conflicto**: G1.md define los códigos de los contratos intergrupales, no obliga a cambiar los endpoints existentes. Por eso la 2.0.0 **conserva `identity.*` en los endpoints existentes** y usa los códigos de G1.md solo en los tres contratos nuevos. `INTERNAL_ERROR` no se usa: G1.md no lo enumera y la API existente conserva `identity.internal_error`. La equivalencia y el impacto están en [`MIGRATION-v2.md`](./MIGRATION-v2.md).

## 7. Claims

**Access token de usuario**: `iss`, `aud` (una), `sub` (`userId`), `client_id`, `scope`, `exp`, `iat`, `nbf`, `jti`, `sid`, `name`, `roles`, `permissions`, `phone_verified`; con el scope `email` concedido, además `email` y `email_verified`.

**Access token de servicio**: `iss`, `aud` (una), `sub` (el `client_id`; no representa a una persona), `client_id`, `scope`, `exp`, `iat`, `nbf`, `jti`, `permissions`. Sin `sid` ni `roles`.

**ID token**: `iss`, `aud` (el `client_id`), `sub`, `exp`, `iat`, `auth_time`, `nonce`, `amr`, `sid`; con `profile`, `name` y `roles`; con `email` concedido, además `email` y `email_verified`. No se acepta como bearer de API.

**UserInfo GET/POST**: `sub` y `name`; con `email` concedido, también `email` y `email_verified` (boolean JSON). No devuelve `roles`, aunque los roles sigan siendo claims de los tokens, ni datos de terceros. Los módulos que necesitan roles consumen el access token o `/me` según su contrato.

Los roles y permisos son una fotografía del momento de emisión. La ventana máxima es la vida del access token.

## 8. Cabeceras y CORS

- `X-Correlation-ID`: se acepta y se devuelve.
- `Cache-Control: no-store` en identidad, contratos intergrupales, sesiones y userinfo.
- `ETag` en catálogos; `Retry-After` en `429`; `WWW-Authenticate: Bearer` en `401`.
- CORS: solo orígenes HTTPS exactos de los clientes registrados (`https://localhost:5173` en desarrollo), sin comodines ni credenciales.

## 9. Versionado

- `info.version` sigue SemVer. La 2.0.0 rompe la 1.x porque aplica el acuerdo; las rutas siguen en `/api/v1` según G1.md. La versión del documento OpenAPI no es la versión de la ruta.
- La 1.0.0 se conserva como referencia histórica en `openapi.v1.yaml`.
- A partir de aquí, los cambios compatibles se publican dentro de `v1`; los incompatibles requieren `/api/v2`, nota de migración y periodo de convivencia (D-014).
- Los consumidores ignoran campos desconocidos y tratan roles o permisos desconocidos como no concedidos.

## 10. Verificación

- `openapi.v2.yaml` es el contrato vigente publicado en runtime y se valida contra el documento servido, las rutas reales y las pruebas HTTP de contrato/E2E.
- `openapi.v1.yaml` se conserva como referencia histórica 1.0.0 sin cambios; sus pruebas específicas permanecen.
- Redocly valida ambas versiones y `oasdiff` compara 1.0.0→2.0.0 con los cinco cambios incompatibles intencionados documentados en `MIGRATION-v2.md`.
- `scripts/export-openapi.sh` regenera y comprueba la copia incrustada 2.0.0, valida el histórico 1.0.0 y verifica el documento servido por HTTP, Swagger UI, ETag/304 y CSP.
- La publicación técnica de la 2.0.0 no declara por sí sola conformidades formales ni cierra tareas o decisiones.
