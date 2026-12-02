# Contrato de identidad G1 — versión 2.0.0

- **Propietario**: equipo G1 (Infraestructura).
- **Consumidores**: G2 (Gestión Deportiva), G3 (Socios y Cuotas) y G4 (Comunicaciones y Equipaciones).
- **Base**: acuerdo de integración G1 v1.1 (2 de diciembre de 2026). Si este contrato y el acuerdo no coinciden, manda el acuerdo y se corrige el contrato.
- **Estado**: lo ejecuta el mock de identidad (`src/G1.Identity.Mock`). No es todavía el servidor OAuth real.
- **Documento normativo**: [`openapi.v1.yaml`](./openapi.v1.yaml), OpenAPI 3.1.
- **Guía de consumo**: [`docs/g1/guia-consumo-identidad.md`](../../../docs/g1/guia-consumo-identidad.md). Cambios: [`docs/g1/CHANGELOG-contrato.md`](../../../docs/g1/CHANGELOG-contrato.md).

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

Los clientes web usan `token_endpoint_auth_method=none`. Las URI son exactas, sin comodines. El mock registra además `g1-portal` (mismo origen) para el portal de ejemplo de G1.

## 3. Audiencias, scopes y permisos

| Recurso | Audiencia | Scope |
| --- | --- | --- |
| API de identidad G1 | `identity-api` | `identity.api` |
| API deportiva G2 | `deportiva-api` | `deportiva.api` |
| API de socios G3 | `socios-api` | `socios.api` |
| API de G4 | `g4-api` | `g4.api` |

- Cada access token tiene **una sola audiencia**: la del único scope de recurso pedido. Pedir dos scopes de recurso devuelve `invalid_scope`.
- Scopes OIDC: `openid profile`; `email` solo si una función lo necesita. `offline_access` está deshabilitado: no hay refresh tokens.
- `permissions` son concesiones explícitas, no se deducen de los roles, y cada token solo lleva las de su audiencia.

| Cliente de servicio | Audiencia | Permisos |
| --- | --- | --- |
| `g3-service` | `identity-api` | `identity.users.verify` |
| `g4-service` | `identity-api` | `identity.contacts.read` |
| `g4-service` | `deportiva-api` | `deportiva.scope.read`, `deportiva.integration.read` |
| `g4-service` | `socios-api` | `socios.events.read`, `socios.quota.status.read`, `socios.recipients.resolve` |

Roles comunes: `club_admin`, `coach`, `player`, `tutor`, `member`, `sponsor`, `supporter`. G1 serializa también los roles de módulo cuando su propietario los asigna: `sports_manager` (G2), `kit_staff` y `communications_staff` (G4). Ningún rol concede acceso por sí solo.

## 4. Contratos intergrupales

| Operación | Token | Respuesta |
| --- | --- | --- |
| `GET /api/v1/identity/users/{userId}/verification` | Servicio con `identity.users.verify` | `200 {userId, status: active\|inactive}`, `404 USER_NOT_FOUND` |
| `GET /api/v1/identity/me/delegations/{subjectUserId}` | Usuario (tutor), audiencia `identity-api` | `200 {subjectUserId, status: active, modules}`, `404 DELEGATION_NOT_FOUND` |
| `POST /api/v1/identity/contacts/lookup` | Servicio con `identity.contacts.read` | `200 {items: [{userId, channels}]}`; solo canales verificados y consentidos |

Las tres operaciones quedan auditadas en el registro del mock.

## 5. Errores

`application/problem+json` con `type`, `title`, `status`, `detail`, `instance` y `code` (más `traceId` y, cuando es seguro, `errors`).

| `code` | HTTP | Cuándo |
| --- | --- | --- |
| `INVALID_REQUEST` | 400 | Petición mal formada. |
| `UNAUTHENTICATED` | 401 | Token ausente, caducado, revocado, con firma o audiencia incorrectas. |
| `FORBIDDEN` | 403 | Token válido sin el permiso necesario, o de servicio donde se exige uno de usuario. |
| `USER_NOT_FOUND` | 404 | La identidad no existe. |
| `DELEGATION_NOT_FOUND` | 404 | No hay delegación activa. |
| `NOT_FOUND` | 404 | Otro recurso inexistente. |
| `RATE_LIMITED` | 429 | Límite superado; ver `Retry-After`. |
| `INTERNAL_ERROR` | 500 | Error no expuesto. |

Los errores OAuth de `/connect/*` usan el formato estándar (`invalid_request`, `invalid_client`, `invalid_grant`, `unauthorized_client`, `unsupported_grant_type`, `invalid_scope`, `access_denied`).

## 6. Claims

**Access token de usuario**: `iss`, `aud` (una), `sub` (`userId`), `client_id`, `scope`, `exp`, `iat`, `nbf`, `jti`, `sid`, `name`, `roles`, `permissions`, `email_verified`, `phone_verified`.

**Access token de servicio**: `iss`, `aud` (una), `sub` (el `client_id`; no representa a una persona), `client_id`, `scope`, `exp`, `iat`, `nbf`, `jti`, `permissions`. Sin `sid` ni `roles`.

**ID token**: `iss`, `aud` (el `client_id`), `sub`, `exp`, `iat`, `auth_time`, `nonce`, `amr`, `sid`; con `profile`, `name` y `roles`; con `email`, `email` y `email_verified`. No se acepta como bearer de API.

Los roles y permisos son una fotografía del momento de emisión. La ventana máxima es la vida del access token: 5 minutos.

## 7. Cabeceras y CORS

- `X-Correlation-ID`: se acepta y se devuelve.
- `Cache-Control: no-store` en identidad, contratos intergrupales, sesiones y userinfo.
- `ETag` en catálogos; `Retry-After` en `429`; `WWW-Authenticate: Bearer` en `401`.
- CORS: solo orígenes HTTPS exactos de los clientes registrados (`https://localhost:5173` en desarrollo), sin comodines ni credenciales.

## 8. Versionado

- `info.version` sigue SemVer. La 2.0.0 rompe la 1.x porque aplica el acuerdo; como nadie integraba aún contra la 1.x, las rutas siguen en `/api/v1` según el acuerdo.
- A partir de aquí, los cambios compatibles se publican dentro de `v1`; los incompatibles requieren `/api/v2`, nota de migración y periodo de convivencia.
- Los consumidores ignoran campos desconocidos y tratan roles o permisos desconocidos como no concedidos.

## 9. Verificación

- El mock sirve este documento en `/openapi/v1.yaml` y en Swagger UI (`/swagger`), solo en desarrollo y pruebas.
- La prueba `Contract_DocumentsExactlyTheMappedRoutes` falla si el mock expone una ruta que no está en el contrato o al revés.
- `tests/G1.Identity.Tests` comprueba códigos HTTP, `problem+json`, claims, audiencias, permisos y los casos del acuerdo.
