# Cobertura del contrato G1

La matriz vigente corresponde a las **23 operaciones de `contracts/openapi.v2.yaml`**. Las 19 operaciones de `openapi.v1.yaml` se conservan como histórico y su correspondencia por método/ruta se verifica en `OpenApiDocumentTests.HistoricalV1OperationsRemainAvailableInCurrentV2Contract`. La 2.0.0 añade tres operaciones intergrupales y documenta POST de UserInfo, ya soportado por el host. Una operación solo se cierra cuando tiene éxito y error validados contra el esquema; un ejemplo OpenAPI o una prueba unitaria no sustituye la aserción HTTP contractual.

La matriz registra el estado real de cada respuesta. T052 permanece abierta hasta cubrir éxito y error contra el esquema para cada operación v2. La matriz HTTP T083 **34/34** es evidencia separada y no sustituye T052 ([evidencia](../../docs/g1/evidencias/t083-34-34.txt)); incluye A35 para la cookie de sesión dedicada.

| Operación | Responsable | Éxito | Error | Estado local |
| --- | --- | --- | --- | --- |
| `getOpenIdConfiguration` | DEV2 | HTTP 200 + esquema | No definido en el contrato | Validada en `OpenIddictConfigurationTests` y `TokenValidationTests`; sin caso de error contractual |
| `getJsonWebKeySet` | DEV2 | HTTP 200 + esquema | No definido en el contrato | Validada en `OpenIddictConfigurationTests`; JWKS consumido en `TokenValidationTests` |
| `authorize` | DEV2 | HTTP 302/200 + esquema | HTTP 400 o redirección de error | Validada en `PkceFlowTests` e `IntegrationAuthorizationTests` |
| `exchangeToken` | DEV2 | HTTP 200 + esquema | HTTP 400 `invalid_grant`/`invalid_client` | Validada en `PkceFlowTests`, `RefreshTokenFlowTests` y `ServiceClientCredentialsTests` |
| `getUserInfo` GET | DEV2/DEV3 | HTTP 200 + `UserInfoResponse` | HTTP 401 sin cuerpo + `WWW-Authenticate` | GET 200/401 validados contra v2 en `TokenValidationTests`; `roles` no se publica en UserInfo |
| `revokeToken` | DEV2 | HTTP 200 sin cuerpo | HTTP 400 + esquema | Validada en `RefreshTokenFlowTests` y `LogoutFlowTests` |
| `logoutOidc` GET | DEV2 | HTTP 200/302 + esquema | HTTP 400 + esquema | Validada en `LogoutFlowTests` |
| `logoutOidcPost` POST | DEV2 | HTTP 204/302 + esquema | HTTP 400 + esquema | Validada en `LogoutFlowTests` |
| `postUserInfo` POST | DEV2 | HTTP 200 + `UserInfoResponse` | HTTP 401 sin cuerpo + `WWW-Authenticate` | POST/GET equivalentes; 200/401 contrastados con `openapi.v2.yaml` en `TokenValidationTests` |
| `verifyUser` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400/401/403/404 + esquema | `IdentityEndpointsTests`; revisar cierre de cada error contra esquema para T052 |
| `getDelegation` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401/404 + esquema | `IdentityEndpointsTests`; revisar cierre de cada error contra esquema para T052 |
| `lookupContacts` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400/401/403 + esquema | `IdentityEndpointsTests` y `ContactIsolationTests`; revisar cierre de cada error contra esquema para T052 |
| `getCurrentIdentity` | DEV3 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en `IdentityEndpointsTests`, `DedicatedSessionCookieTests` y matriz T083 34/34 (A35) |
| `getUserSummary` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401, 403 y 404 + esquema | Validada en `IdentityEndpointsTests` |
| `lookupUsers` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400, 401 y 403 + esquema | Validada en `IdentityEndpointsTests` |
| `listSessions` | DEV4 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en CI; integración OIDC cubierta por `SmartAuthenticationTests` |
| `revokeSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 y 404 + esquema | Validada en CI; revocación OpenIddict en `RefreshTokenFlowTests` |
| `revokeAllSessions` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | Validada en CI; revocación OpenIddict en `RefreshTokenFlowTests` |
| `logoutCurrentSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | Validada en CI; logout OIDC en `LogoutFlowTests` |
| `listRoles` | DEV4 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en CI |
| `listPermissions` | DEV4 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en CI |
| `listMockPersonas` | DEV3 | HTTP 200 + esquema | HTTP 404 + esquema | Pruebas de DEV3 integradas y CI en verde |
| `resetMock` | DEV3 | HTTP 204 sin cuerpo | HTTP 404 + esquema | Pruebas de DEV3 integradas y CI en verde |

## Respuestas sin cuerpo

El contrato ya incluye `x-success-example` con cuerpo `null` para:

- `DELETE /api/v1/identity/sessions/{sessionId}`.
- `POST /api/v1/identity/sessions/revoke-all`.
- `POST /api/v1/identity/logout`.
- Las operaciones OIDC sin cuerpo están cubiertas por `LogoutFlowTests` y `RefreshTokenFlowTests` en el candidato integrado.

## Cobertura transversal disponible

`ContractResponseAssertions` compara respuestas HTTP de sesiones, catálogos, identidad y UserInfo con los esquemas de `openapi.v2.yaml`. En la revisión DEV2 sobre `fb83f35`, la suite Release ejecutó **470 pruebas: 469 correctas, 1 omitida (T061), 0 fallidas**. `G1.Identity.CompatibilityTests`: **8/8**. La matriz HTTP T083 **34/34** es evidencia separada y no sustituye esta suite. T052 continúa abierto mientras queden respuestas HTTP de la matriz sin validación de esquema.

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
