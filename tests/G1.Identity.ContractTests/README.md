# Cobertura del contrato G1

Matriz de las 19 operaciones declaradas en `contracts/openapi.v1.yaml`. Una operación solo se considera cerrada cuando dispone de un caso de éxito y uno de error validados contra el esquema. Las pruebas unitarias de servicio se registran como cobertura parcial, no como sustitución de la prueba HTTP contractual.

| Operación | Responsable | Éxito | Error | Estado local |
| --- | --- | --- | --- | --- |
| `getOpenIdConfiguration` | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Implementada en la PR borrador #17; falta integración y validación contractual |
| `getJsonWebKeySet` | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Implementada en la PR borrador #17; falta integración y validación contractual |
| `authorize` | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Implementada en la PR borrador #17; falta integración y validación contractual |
| `exchangeToken` | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Implementada en la PR borrador #17; falta integración y validación contractual |
| `getUserInfo` | DEV2/DEV3 | Pendiente en la rama común | Pendiente en la rama común | Implementada en la PR borrador #17; falta integración y validación contractual |
| `revokeToken` | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Implementada en la PR borrador #17; falta integración y validación contractual |
| `logoutOidc` GET | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Logout con hint en la PR borrador #17; sin hint pendiente |
| `logoutOidcPost` POST | DEV2 | Pendiente en la rama común | Pendiente en la rama común | Logout con hint en la PR borrador #17; sin hint pendiente |
| `getCurrentIdentity` | DEV3 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en `IdentityEndpointsTests`; falta comprobar Bearer real de DEV2 |
| `getUserSummary` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401, 403 y 404 + esquema | Validada en `IdentityEndpointsTests`; falta comprobar Bearer real de DEV2 |
| `lookupUsers` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400, 401 y 403 + esquema | Validada en `IdentityEndpointsTests`; falta comprobar Bearer real de DEV2 |
| `listSessions` | DEV4 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en CI; integración OIDC pendiente |
| `revokeSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 y 404 + esquema | Validada en CI; revocación OpenIddict pendiente |
| `revokeAllSessions` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | Validada en CI; revocación OpenIddict pendiente |
| `logoutCurrentSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | Validada en CI; logout OIDC pendiente |
| `listRoles` | DEV4 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en CI |
| `listPermissions` | DEV4 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en CI |
| `listMockPersonas` | DEV3 | HTTP 200 + esquema | HTTP 404 + esquema | Pruebas de DEV3 integradas y CI en verde |
| `resetMock` | DEV3 | HTTP 204 sin cuerpo | HTTP 404 + esquema | Pruebas de DEV3 integradas y CI en verde |

## Respuestas sin cuerpo

El contrato ya incluye `x-success-example` con cuerpo `null` para:

- `DELETE /api/v1/identity/sessions/{sessionId}`.
- `POST /api/v1/identity/sessions/revoke-all`.
- `POST /api/v1/identity/logout`.
- Las operaciones OIDC sin cuerpo que correspondan deben verificarse al integrar el trabajo de DEV2.

## Cobertura transversal disponible

`ContractResponseAssertions` compara respuestas HTTP de sesiones, catálogos e identidad con los esquemas del OpenAPI normativo, incluidos éxito y error. Las PR #16, #18, #21 y #22 pasaron la CI. Las operaciones OIDC siguen pendientes de integración y de pruebas de contrato completas.

Pendiente de revisar con DEV1: `GET /sessions` devuelve 400 ante paginación inválida, pero el contrato no enumera esa respuesta. Los catálogos devuelven 304 con `If-None-Match`, también sin respuesta explícita en el contrato. No se cambia el OpenAPI desde DEV4.

- `ErrorMappingTests`: esquema RFC 9457, códigos estables y separación de errores OAuth.
- `AuthorizationTests`: denegación por defecto, permisos desconocidos, distinción entre sesión ausente e inválida, auditoría de 403 y protección frente a la omisión de antiforgery mediante una cabecera Bearer falsa.
- `SecurityHeadersAndSecretScanTests`: detección de claves privadas y tokens reales.
- `PipelineIntegrationTests`: correlación, cabeceras, CSP, CORS, antiforgery y `Retry-After`.
- `SwaggerAvailabilityTests`: publicación del contrato y validación condicional por `ETag`.
- `AuditTests` y `SessionEndpointTests`: auditoría minimizada y eventos HTTP de revocación y logout, sin duplicar la auditoría al repetir una revocación.
