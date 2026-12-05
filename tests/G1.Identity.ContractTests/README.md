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

## Rendimiento local de `/me` (T061)

`PerformanceTests` mide `GET /api/v1/identity/me` contra un host local real.
Arranca el host en Release con HTTPS de confianza y `/me` implementado. Obtén
un access token vigente de ese mismo proveedor para una persona ficticia y
inyéctalo como `G1_ME_ACCESS_TOKEN` en el entorno del proceso. Usa el ID real de
esa persona como `G1_ME_USER_ID`. No registres el token ni lo guardes en el
repositorio.

```powershell
dotnet build tests/G1.Identity.ContractTests -c Release
$env:G1_ME_ORIGIN = 'https://localhost:7180'
# Con G1_ME_ACCESS_TOKEN y G1_ME_USER_ID ya configuradas:
dotnet tests/G1.Identity.ContractTests/bin/Release/net10.0/G1.Identity.ContractTests.dll `
  -class '*PerformanceTests' -showLiveOutput
```

La prueba exige un `200` autenticado con el esquema de `/me` y un `401` sin
credenciales. Excluye ambas comprobaciones y cinco peticiones de calentamiento.
Cronometra 100 peticiones consecutivas hasta recibir el cuerpo completo,
sin contar las aserciones, e informa cada duración. Todas deben devolver
`200`, la identidad esperada y `Cache-Control: no-store`; un `429` u otro
error invalida la ejecución. El p95 es la muestra en la posición
`ceil(0,95 × n)` al ordenar de menor a mayor, y debe ser **< 200 ms**.
Ejecuta esta medición sin otras cargas paralelas contra el mismo host.

Sin `G1_ME_ORIGIN`, la prueba se omite. Un `404` en la comprobación inicial
también la omite sin tomar muestras. El worktree de DEV2 (`6464dce`) devolvió
`404` con un Bearer real, de modo que T061 sigue bloqueada y no hay p95.
`/connect/userinfo` no se usa como sustituto.
