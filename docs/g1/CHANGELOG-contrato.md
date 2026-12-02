# Cambios del contrato de identidad G1

Versiones de [`openapi.v1.yaml`](../../specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml). Política: los cambios compatibles se publican dentro de `v1`; los incompatibles requieren `/api/v2`, nota de migración y periodo de convivencia.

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
