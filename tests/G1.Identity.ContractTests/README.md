# Cobertura del contrato G1

La matriz vigente corresponde a las **23 operaciones de `contracts/openapi.v2.yaml`**. Las 19 operaciones de `openapi.v1.yaml` se conservan como histórico y su correspondencia por método/ruta se verifica en `OpenApiDocumentTests.HistoricalV1OperationsRemainAvailableInCurrentV2Contract`. La 2.0.0 añade tres operaciones intergrupales y documenta POST de UserInfo, ya soportado por el host. Una operación solo se cierra cuando tiene éxito y error validados contra el esquema; un ejemplo OpenAPI o una prueba unitaria no sustituye la aserción HTTP contractual.

**T052 está completada**: las 23 operaciones tienen al menos una respuesta de éxito y una de error validadas contra el esquema de `openapi.v2.yaml`. Las respuestas sin cuerpo se contrastan con el cuerpo vacío y conservan `x-success-example`. Las pruebas OIDC invocan `ContractResponseAssertions.MatchesAsync` con `validateHeaders: true` para comprobar también las cabeceras documentadas (`Location`, `Cache-Control`, `WWW-Authenticate`) y el HTML de confirmación de logout. La matriz HTTP T083 **34/34** es evidencia separada y no sustituye T052 ([evidencia](../../docs/g1/evidencias/t083-34-34.txt)); incluye A35 para la cookie de sesión dedicada.

| Operación | Responsable | Éxito | Error | Evidencia local |
| --- | --- | --- | --- | --- |
| `getOpenIdConfiguration` | DEV2 | HTTP 200 + esquema | HTTP 500 + problema | `OpenIddictConfigurationTests`: éxito real y fallo controlado de la operación |
| `getJsonWebKeySet` | DEV2 | HTTP 200 + esquema | HTTP 500 + problema | `OpenIddictConfigurationTests`: éxito real y fallo controlado de la operación |
| `authorize` | DEV2 | HTTP 302 con `Location` y `Cache-Control: no-store` | HTTP 400 `OAuthError` JSON | `PkceFlowTests` e `IntegrationAuthorizationTests`; cabeceras y JSON contrastados con v2 |
| `exchangeToken` | DEV2 | HTTP 200 + esquema y `Cache-Control: no-store` | HTTP 400 `OAuthError` JSON | `TokenValidationTests`, `PkceFlowTests` y `RefreshTokenFlowTests` |
| `getUserInfo` GET | DEV2/DEV3 | HTTP 200 + `UserInfoResponse` y `Cache-Control: no-store` | HTTP 401 sin cuerpo + `WWW-Authenticate` | `TokenValidationTests`; `roles` no se publica en UserInfo |
| `revokeToken` | DEV2 | HTTP 200 sin cuerpo | HTTP 400 `OAuthError` JSON | `RefreshTokenFlowTests` contrasta éxito vacío, error y `x-success-example` |
| `logoutOidc` GET | DEV2 | HTTP 200 HTML de confirmación con `Cache-Control: no-store` | HTTP 400 `OAuthError` JSON | `LogoutFlowTests` contrasta confirmación, ausencia de revocación en GET y error |
| `logoutOidcPost` POST | DEV2 | HTTP 204 sin cuerpo o 302 con `Location` | HTTP 400 `OAuthError` JSON | `LogoutFlowTests` contrasta ambas variantes de éxito y errores de antiforgery/reutilización |
| `postUserInfo` POST | DEV2 | HTTP 200 + `UserInfoResponse` y `Cache-Control: no-store` | HTTP 401 sin cuerpo + `WWW-Authenticate` | `TokenValidationTests`; equivalencia con GET y contraste con v2 |
| `verifyUser` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400/401/403/404 + esquema | `IdentityEndpointsTests` contrasta el éxito y esos errores con v2 |
| `getDelegation` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401/404 + esquema | `IdentityEndpointsTests` contrasta el éxito y esos errores con v2 |
| `lookupContacts` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400/401/403 + esquema | `IdentityEndpointsTests` contrasta el éxito y esos errores con v2; `ContactIsolationTests` cubre el aislamiento |
| `getCurrentIdentity` | DEV3 | HTTP 200 + esquema | HTTP 401 + esquema | `IdentityEndpointsTests`, `DedicatedSessionCookieTests` y matriz T083 34/34 (A35) |
| `getUserSummary` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 401, 403 y 404 + esquema | `IdentityEndpointsTests` |
| `lookupUsers` | DEV3/DEV4 | HTTP 200 + esquema | HTTP 400, 401 y 403 + esquema | `IdentityEndpointsTests` |
| `listSessions` | DEV4 | HTTP 200 + esquema | HTTP 400/401 + esquema | `SessionEndpointTests` contrasta las tres respuestas, incluido el `400` de paginación |
| `revokeSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 y 404 + esquema | `SessionEndpointTests`; revocación OpenIddict en `RefreshTokenFlowTests` |
| `revokeAllSessions` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | `SessionEndpointTests`; revocación OpenIddict en `RefreshTokenFlowTests` |
| `logoutCurrentSession` | DEV4 | HTTP 204 sin cuerpo | HTTP 401 + esquema | `SessionEndpointTests`; logout OIDC en `LogoutFlowTests` |
| `listRoles` | DEV4 | HTTP 200 + esquema; 304 sin cuerpo | HTTP 401 + esquema | `CatalogTests` contrasta las tres respuestas y verifica el `ETag` |
| `listPermissions` | DEV4 | HTTP 200 + esquema; 304 sin cuerpo | HTTP 401 + esquema | `CatalogTests` contrasta las tres respuestas y verifica el `ETag` |
| `listMockPersonas` | DEV3 | HTTP 200 + esquema | HTTP 404 + esquema | `MockFixturesTests` contrasta el listado y la ausencia en entornos no habilitados |
| `resetMock` | DEV3 | HTTP 204 sin cuerpo | HTTP 404 + esquema | `MockFixturesTests` contrasta el reset idempotente y la ausencia en entornos no habilitados |

## Respuestas sin cuerpo

El contrato incluye `x-success-example` con cuerpo `null` para:

- `DELETE /api/v1/identity/sessions/{sessionId}`.
- `POST /api/v1/identity/sessions/revoke-all`.
- `POST /api/v1/identity/logout`.
- `POST /connect/revoke`.
- Las respuestas 204/302 de `/connect/logout`.

`ContractResponseAssertions` exige cuerpo vacío cuando la respuesta no declara `content`, de modo que las pruebas cubren los 204, el 200 de revocación y el 401 sin cuerpo de UserInfo.

## Cobertura transversal disponible

`ContractResponseAssertions` compara respuestas HTTP con `openapi.v2.yaml`, incluido el esquema JSON, el estado, el media type, los cuerpos vacíos y, cuando se solicita, las cabeceras documentadas. En Release sobre esta integración se registraron **480 pruebas: 479 correctas, 1 omitida (T061 sin `G1_ME_ORIGIN`), 0 fallidas**; `PerformanceTests` se ejecutó aparte con host real y un Bearer vigente: **1/1, p95 3.652 ms**. Compatibilidad: **8/8**.

- `ErrorMappingTests`: esquema RFC 9457, códigos estables y separación de errores OAuth.
- `AuthorizationTests`: denegación por defecto, permisos desconocidos, distinción entre sesión ausente e inválida, auditoría de 403 y protección frente a la omisión de antiforgery mediante una cabecera Bearer falsa.
- `InvalidTokenTests`: caducado, revocado, firma inválida, `alg=none`, emisor incorrecto y audiencia incorrecta rechazados en `/me`.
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

Sin `G1_ME_ORIGIN`, la prueba se omite. La medición controlada del 2026-12-21
sobre esta integración obtuvo **1/1 con p95 3.652 ms** (`n=100`,
`calentamiento=5`). Un `404` con `G1_ME_ORIGIN` configurado sigue siendo un
fallo; `/connect/userinfo` no se usa como sustituto.
