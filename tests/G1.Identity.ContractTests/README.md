# Cobertura del contrato G1

La matriz vigente corresponde a las **23 operaciones de `contracts/openapi.v2.yaml`**. Las 19 operaciones de `openapi.v1.yaml` se conservan como histórico y su correspondencia por método/ruta se verifica en `OpenApiDocumentTests.HistoricalV1OperationsRemainAvailableInCurrentV2Contract`. La 2.0.0 añade tres operaciones intergrupales y documenta POST de UserInfo, ya soportado por el host. Una operación solo se cierra cuando tiene éxito y error validados contra el esquema; un ejemplo OpenAPI o una prueba unitaria no sustituye la aserción HTTP contractual.

La matriz registra el estado real de cada respuesta. T052 permanece abierta hasta cubrir éxito y error contra el esquema para cada operación v2. La matriz HTTP T083 **34/34** es evidencia separada y no sustituye T052 ([evidencia](../../docs/g1/evidencias/t083-34-34.txt)); incluye A35 para la cookie de sesión dedicada.

| Operación | Responsable | Éxito | Error | Estado local |
| --- | --- | --- | --- | --- |
| `getOpenIdConfiguration` | DEV2 | HTTP 200 + esquema | HTTP 500 | `OpenIddictConfigurationTests` valida el 200 contra v2; falta provocar un fallo propio de la operación |
| `getJsonWebKeySet` | DEV2 | HTTP 200 + esquema | HTTP 500 | `OpenIddictConfigurationTests` valida el 200 contra v2; falta provocar un fallo propio de la operación |
| `authorize` | DEV2 | HTTP 302 con `Location` | HTTP 400 o redirección de error | `PkceFlowTests` e `IntegrationAuthorizationTests` cubren el comportamiento; pendiente el contraste completo con v2 |
| `exchangeToken` | DEV2 | HTTP 200 + esquema | Error OAuth documentado | `PkceFlowTests`, `RefreshTokenFlowTests` y `ServiceClientCredentialsTests` cubren el flujo; pendiente el contraste completo con v2 |
| `getUserInfo` GET | DEV2/DEV3 | HTTP 200 + `UserInfoResponse` | HTTP 401 sin cuerpo + `WWW-Authenticate` | GET 200/401 validados contra v2 en `TokenValidationTests`; `roles` no se publica en UserInfo |
| `revokeToken` | DEV2 | HTTP 200 sin cuerpo | HTTP 400 + esquema | Flujo cubierto en `RefreshTokenFlowTests`; pendiente el contraste completo con v2 |
| `logoutOidc` GET | DEV2 | HTTP 200/302 | HTTP 400 | `LogoutFlowTests` cubre el comportamiento; pendiente el contraste completo con v2 |
| `logoutOidcPost` POST | DEV2 | HTTP 204/302 | HTTP 400 | `LogoutFlowTests` cubre el comportamiento; pendiente el contraste completo con v2 |
| `postUserInfo` POST | DEV2 | HTTP 200 + `UserInfoResponse` | HTTP 401 sin cuerpo + `WWW-Authenticate` | POST/GET equivalentes; 200/401 contrastados con `openapi.v2.yaml` en `TokenValidationTests` |
| `verifyUser` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400/401/403/404 + esquema | `IdentityEndpointsTests` contrasta el éxito y esos errores con v2 |
| `getDelegation` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401/404 + esquema | `IdentityEndpointsTests` contrasta el éxito y esos errores con v2 |
| `lookupContacts` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400/401/403 + esquema | `IdentityEndpointsTests` contrasta el éxito y esos errores con v2; `ContactIsolationTests` cubre el aislamiento |
| `getCurrentIdentity` | DEV3 | HTTP 200 + esquema | HTTP 401 + esquema | Validada en `IdentityEndpointsTests`, `DedicatedSessionCookieTests` y matriz T083 34/34 (A35) |
| `getUserSummary` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401, 403 y 404 + esquema | Validada en `IdentityEndpointsTests` |
| `lookupUsers` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400, 401 y 403 + esquema | Validada en `IdentityEndpointsTests` |
| `listSessions` | DEV4 | HTTP 200 + esquema | HTTP 400/401 + esquema | `SessionEndpointTests` contrasta las tres respuestas, incluido el `400` de paginación |
| `revokeSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 y 404 + esquema | Validada en CI; revocación OpenIddict en `RefreshTokenFlowTests` |
| `revokeAllSessions` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | Validada en CI; revocación OpenIddict en `RefreshTokenFlowTests` |
| `logoutCurrentSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | Validada en CI; logout OIDC en `LogoutFlowTests` |
| `listRoles` | DEV4 | HTTP 200 + esquema; 304 sin cuerpo | HTTP 401 + esquema | `CatalogTests` contrasta las tres respuestas y verifica el `ETag` |
| `listPermissions` | DEV4 | HTTP 200 + esquema; 304 sin cuerpo | HTTP 401 + esquema | `CatalogTests` contrasta las tres respuestas y verifica el `ETag` |
| `listMockPersonas` | DEV3 | HTTP 200 + esquema | HTTP 404 + esquema | Pruebas de DEV3 integradas y CI en verde |
| `resetMock` | DEV3 | HTTP 204 sin cuerpo | HTTP 404 + esquema | Pruebas de DEV3 integradas y CI en verde |

## Respuestas sin cuerpo

El contrato ya incluye `x-success-example` con cuerpo `null` para:

- `DELETE /api/v1/identity/sessions/{sessionId}`.
- `POST /api/v1/identity/sessions/revoke-all`.
- `POST /api/v1/identity/logout`.
- Las operaciones OIDC sin cuerpo están cubiertas por `LogoutFlowTests` y `RefreshTokenFlowTests` en el candidato integrado.

## Cobertura transversal disponible

`ContractResponseAssertions` compara respuestas HTTP con `openapi.v2.yaml`.
En Release sobre `440c70c`, se registraron **470 pruebas: 469 correctas, 1
omitida (T061), 0 fallidas**. En `fb83f35` fueron **467: 466 correctas, 1
omitida, 0 fallidas**. Compatibilidad: **8/8** en ambos. El refuerzo de T052
añade aserciones HTTP a casos existentes sin aumentar ese recuento.

T052 sigue abierta. Los fallos `500` de discovery y JWKS requieren que
DEV1/DEV2 acuerden cómo inducir un fallo de la operación dentro del host de
pruebas; no basta con provocar un error en una ruta distinta. DEV2/DEV4
deben completar el contraste de autorización, token, revocación y logout,
incluidas cabeceras, contenido HTML o cuerpos vacíos según el caso. La
matriz T083 **34/34** es evidencia separada.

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
