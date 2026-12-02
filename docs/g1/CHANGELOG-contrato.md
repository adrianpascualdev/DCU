# Cambios del contrato de identidad G1

Versiones de [`openapi.v1.yaml`](../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml). Política: los cambios compatibles se publican dentro de `v1`; los incompatibles requieren `/api/v2`, nota de migración y periodo de convivencia.

## 2.0.0 — 2026-12-02

Alinea el contrato con el acuerdo de integración G1 v1.1. Es incompatible con la 1.x; como ningún módulo integraba aún contra ella, las rutas siguen en `/api/v1`, como fija el acuerdo.

**Nuevo**

- Clientes `g2-web`, `g3-web` y `g4-web` (públicos, PKCE S256, `https://localhost:5173/auth/callback` y `/auth/logout-callback`) y `g3-service` y `g4-service` (confidenciales, Client Credentials con `client_secret_basic` o `client_secret_post`).
- Audiencias `identity-api`, `deportiva-api`, `socios-api` y `g4-api`, con sus scopes. Cada access token tiene una sola audiencia.
- `GET /api/v1/identity/users/{userId}/verification` (G3), `GET /api/v1/identity/me/delegations/{subjectUserId}` (G2 y G3) y `POST /api/v1/identity/contacts/lookup` (G4).
- Permisos de servicio emitidos por audiencia: `identity.users.verify`, `identity.contacts.read`, `deportiva.scope.read`, `deportiva.integration.read`, `socios.events.read`, `socios.quota.status.read` y `socios.recipients.resolve`.
- Roles de catálogo con `kind` (`common` o `module`) y `ownerModule`. `roles` en el ID token y en userinfo con `profile`.
- Personas nuevas: `player.minor-sport`, `member.no-consent` y `tutor.no-delegation`. Las personas publican `verificationStatus`, `channels` y `delegations`.

**Cambiado**

- Códigos de error: `INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `NOT_FOUND`, `RATE_LIMITED`, `INTERNAL_ERROR`. `detail` e `instance` son obligatorios.
- Los permisos ya no se deducen de los roles: son concesiones explícitas.
- La API de identidad solo acepta Bearer con audiencia `identity-api` y scope `identity.api`. Un token de servicio en un endpoint de usuario responde 403.
- CORS solo con orígenes HTTPS exactos y sin credenciales.

**Eliminado**

- Refresh tokens, `offline_access` y el grant `refresh_token`.
- Audiencias `g2-api` y `g3-api`, clientes `cli_*` y el cliente `cli_mock_spa`.
- Autenticación por cookie en la API y la cabecera `X-G1-CSRF`.
- Permiso `identity.admin`.

**Punto abierto**: la delegación exige el token del tutor con audiencia `identity-api`, pero el backend de G2 o G3 recibe un token de su propia audiencia. Falta acordar cómo lo obtiene (por ejemplo, un segundo login silencioso del frontend con `identity.api`).

## 1.1.0 — 2026-12-02

Cambios compatibles, sin rutas ni campos eliminados.

- **Audiencias**: el access token del mock incluye `identity-api`, `g2-api`, `g3-api` y `g4-api` para que cada módulo valide la suya (D-016, provisional).
- **Claims**: el access token incluye `name`; el ID token incluye `name` con el scope `profile`, y `email` y `email_verified` con el scope `email`.
- **Autorización**: la respuesta de `/connect/authorize` incluye `iss` (RFC 9207); se documentan los errores por redirección.
- **Descubrimiento**: `token_endpoint_auth_methods_supported` es `[none]` (solo clientes públicos con PKCE), y se añaden `response_modes_supported` y los claims `phone_verified`, `auth_time`, `nonce` y `amr`.
- **Protección CSRF**: con la cookie de sesión, las escrituras exigen la cabecera `X-G1-CSRF`; se añade `400` a `DELETE /sessions/{sessionId}`, `POST /sessions/revoke-all` y `POST /logout`.
- **Paginación**: `400` documentado en `GET /sessions` y `GET /mock/personas` para `page` o `pageSize` fuera de rango.
- **Catálogos**: parámetro `If-None-Match` y respuesta `304`.
- **Mock**: cabecera opcional `X-Mock-Reset-Token` en `POST /mock/reset`.
- **Fechas**: ISO 8601 en UTC con sufijo `Z` en todas las respuestas.
- **Publicación**: el documento se sirve en `/openapi/v1.yaml` (en lugar de `/openapi/v1.json`) y en Swagger UI (`/swagger`), solo en desarrollo y pruebas.

## 1.0.0 — 2026-11-24

Versión inicial de la fase A: superficie OIDC (descubrimiento, JWKS, autorización con PKCE S256, token, userinfo, revocación y logout), API de identidad (`/me`, resumen y lote de usuarios, sesiones, logout y catálogos) y endpoints del mock (personas y reset).
