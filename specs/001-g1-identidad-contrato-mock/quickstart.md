# Quickstart: validación del contrato y del mock (fase A)

**Feature**: `001-g1-identidad-contrato-mock` | **Fecha**: 2026-11-24 (actualizado 2026-12-20)

Guía ejecutable para comprobar que el contrato y el mock cumplen los escenarios de la fase A. No sustituye a las pruebas automatizadas ni incluye código de implementación: describe comandos, resultados esperados y criterios de aceptación.

## 1. Requisitos previos

- .NET SDK 10.0.405 (`dotnet --version`).
- Node.js LTS y npm (solo para construir el selector React).
- `curl`, `openssl` y `jq` (los ejemplos de la sección 17 lo usan).
- Puertos libres `7180` (HTTPS) y `5180` (HTTP).
- Certificado de desarrollo confiable: `dotnet dev-certs https --trust`.
- Navegador Chromium instalado por Playwright para las pruebas E2E (el script de instalación usa PowerShell 7 `pwsh`; en Linux sin `pwsh` puede invocarse el Node incluido por Playwright como se indica en la sección 10).

> **Aviso**: el mock usa EF Core InMemory. Todos los datos, sesiones y tokens se pierden al reiniciar. No usar datos reales. ADR-0002 fue ratificado por equipo G1 el 2026-11-25 como excepción académica para desarrollo, demostración y pruebas; la persistencia relacional sigue pendiente antes de datos reales o producción.

## 2. Arranque

```bash
# 1. Restaurar y compilar
dotnet restore G1.Identity.slnx
dotnet build G1.Identity.slnx

# 2. Construir el selector React (una vez o tras cambios)
cd src/G1.Identity.Mock.Ui
npm ci
npm run build
cd ../../..

# 3. Arrancar el mock
dotnet run --project src/G1.Identity.Mock
```

Resultado esperado:

- El mock escucha en `https://localhost:7180` y `http://localhost:5180`.
- Los logs advierten de que la persistencia es InMemory y los datos son ficticios.
- No se publica ningún endpoint fuera del contrato; `/health` no forma parte de la fase A.

## 3. Swagger UI y contrato

1. Abrir `https://localhost:7180/swagger`.
2. Comprobar que carga el documento OpenAPI 3.1 vigente (`info.version=2.0.0`) y que aparecen las etiquetas `OIDC`, `Integration`, `Identity`, `Sessions`, `Catalog` y `Mock`.
3. Abrir `https://localhost:7180/openapi/v1.json` y verificar `openapi: 3.1.0`, `info.version: 2.0.0`, 21 rutas y 23 operaciones.
4. Comparar el documento con `specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml`; `openapi.v1.yaml` se conserva como referencia histórica 1.0.0.

```bash
curl -sS -k "https://localhost:7180/openapi/v1.json" | jq '{openapi, version: .info.version, routes: (.paths | length)}'
```

Resultado esperado: `{"openapi":"3.1.0","version":"2.0.0","routes":21}`. Swagger UI solo está disponible en Development/Testing; en otro entorno responde `404`.

## 4. Flujo Authorization Code + PKCE

Este flujo demuestra que el mock no usa atajos: la persona se autentica, pero los tokens solo se emiten canjeando un código con PKCE.

Ejecuta los bloques en la misma sesión de Bash. Usa `-k` únicamente con el certificado local de desarrollo. Al terminar las comprobaciones, sal de la sesión temporal con `exit` para borrar sus archivos.

```bash
bash
```

```bash
set -e
umask 077
WORK=$(mktemp -d)
trap 'rm -rf -- "$WORK"' EXIT
cd "$WORK"
: > cookies.txt

# Variables de ejemplo
ISSUER=https://localhost:7180
CLIENT_ID=cli_mock_spa
REDIRECT_URI=https://localhost:3000/callback
STATE=$(openssl rand -hex 8)
NONCE=$(openssl rand -hex 8)

# 1. Generar code_verifier y code_challenge S256
VERIFIER=$(openssl rand -base64 64 | tr -d '=+/' | cut -c1-64)
CHALLENGE=$(printf %s "$VERIFIER" | openssl dgst -sha256 -binary | openssl base64 -A | tr '+/' '-_' | tr -d '=')

# 2. Iniciar la autorización y seguir hasta el selector real
SELECTOR_STATUS=$(curl -sS -k -c cookies.txt -b cookies.txt -L \
  --get "$ISSUER/connect/authorize" \
  --data-urlencode response_type=code \
  --data-urlencode client_id="$CLIENT_ID" \
  --data-urlencode redirect_uri="$REDIRECT_URI" \
  --data-urlencode scope="openid profile email identity.api" \
  --data-urlencode state="$STATE" \
  --data-urlencode nonce="$NONCE" \
  --data-urlencode code_challenge="$CHALLENGE" \
  --data-urlencode code_challenge_method=S256 \
  -o selector.html -w '%{http_code}')
test "$SELECTOR_STATUS" = 200

# 3. Extraer el contexto de la selección del HTML servido por el selector
REQUEST_URI=$(sed -n 's/.*data-request-uri="\([^"]*\)".*/\1/p' selector.html | head -1)
ANTIFORGERY=$(sed -n 's/.*data-antiforgery="\([^"]*\)".*/\1/p' selector.html | head -1)
test -n "$REQUEST_URI"
test -n "$ANTIFORGERY"

# 4. Autenticar la persona mediante el POST nativo del selector
POST_STATUS=$(curl -sS -k -b cookies.txt -c cookies.txt -D post_headers.txt -o /dev/null \
  -X POST "$ISSUER/identity/select-persona" \
  --data-urlencode "requestUri=$REQUEST_URI" \
  --data-urlencode "clientId=$CLIENT_ID" \
  --data-urlencode "personaKey=coach.ana" \
  --data-urlencode "__RequestVerificationToken=$ANTIFORGERY" -w '%{http_code}')
test "$POST_STATUS" = 303

# 5. Reanudar la autorización y extraer el código del callback
RESUMED=$(grep -i '^location:' post_headers.txt | sed -E 's/^[Ll]ocation: //' | tr -d '\r')
case "$RESUMED" in /*) RESUMED="$ISSUER$RESUMED" ;; esac
AUTH_STATUS=$(curl -sS -k -b cookies.txt -c cookies.txt -D auth_headers.txt -o /dev/null "$RESUMED" -w '%{http_code}')
test "$AUTH_STATUS" = 302
CALLBACK=$(grep -i '^location:' auth_headers.txt | sed -E 's/^[Ll]ocation: //' | tr -d '\r')
test "${CALLBACK%%\?*}" = "$REDIRECT_URI"
CODE=$(printf '%s' "$CALLBACK" | sed -nE 's/.*[?&]code=([^&]+).*/\1/p')
CALLBACK_STATE=$(printf '%s' "$CALLBACK" | sed -E 's/.*[?&]state=([^&]+).*/\1/')
test -n "$CODE"
test "$CALLBACK_STATE" = "$STATE"
```

Resultado esperado:

- El primer `GET /connect/authorize` redirige a OpenIddict con `request_uri` y después al selector; la página guardada en `selector.html` responde 200.
- El POST del selector responde 303.
- El `Location` final apunta a `https://localhost:3000/callback?code=...&state=...` y el `state` coincide.
- No existe atajo `mock_persona` en `/connect/authorize`: la sesión se crea con el POST del selector y la cookie `__Host-g1.session`.

```bash
# 6. Canjear el código (única vía de emisión de tokens)
TOKEN_STATUS=$(curl -sS -k -X POST "$ISSUER/connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode grant_type=authorization_code \
  --data-urlencode code="$CODE" \
  --data-urlencode redirect_uri="$REDIRECT_URI" \
  --data-urlencode client_id="$CLIENT_ID" \
  --data-urlencode code_verifier="$VERIFIER" -o token.json -w '%{http_code}')
test "$TOKEN_STATUS" = 200
```

Resultado esperado:

- `access_token`, `id_token`, `token_type=Bearer`, `expires_in` próximo a 300 segundos (299/300 según la frontera del segundo) y `scope`.
- `refresh_token` si se solicitó `offline_access`.
- Repetir el canje con el mismo código devuelve `400 invalid_grant`.
- Un `code_verifier` incorrecto devuelve `400 invalid_grant`.
- El access token lleva `aud=identity-api` y el ID token `aud=client_id`; se validan por separado con JWKS.

## 5. Llamada a `/me`

```bash
ACCESS_TOKEN=$(jq -r .access_token token.json)
curl -sS -k "$ISSUER/api/v1/identity/me" \
  -H "Authorization: Bearer $ACCESS_TOKEN" | jq
```

Resultado esperado: `userId`, `displayName`, `email`, `emailVerified`, `phoneVerified`, `roles`, `permissions`, `sessionId`, `authenticatedAt`, `expiresAt` y `authenticationMethods`. La cabecera incluye `Cache-Control: no-store`.

Comprobaciones de denegación:

```bash
# Sin credencial -> 401 identity.session.required
curl -sS -k -i "$ISSUER/api/v1/identity/me" | head -20

# Token manipulado -> 401 identity.session.invalid
curl -sS -k -i "$ISSUER/api/v1/identity/me" -H "Authorization: Bearer token.invalido" | head -20
```

## 6. Userinfo y ausencia de contacto de terceros

```bash
curl -sS -k "$ISSUER/connect/userinfo" -H "Authorization: Bearer $ACCESS_TOKEN" | jq

# POST está soportado con formulario URL-encoded vacío y el mismo Bearer
curl -sS -k -X POST "$ISSUER/connect/userinfo" \
  -H "Authorization: Bearer $ACCESS_TOKEN" \
  -H "Content-Type: application/x-www-form-urlencoded" --data '' | jq
```

Resultado esperado: solo `sub` y `name` del usuario autenticado y, si el token tiene concedido el scope `email`, `email` y `email_verified` como booleano JSON. Ambos métodos devuelven `401` sin cuerpo y con `WWW-Authenticate` cuando se rechaza la credencial. UserInfo no permite consultar a terceros; para el acceso de servicio a canales consentidos en 2.0.0, consulta la sección 17.

## 7. Sesiones, logout y revocación

```bash
# Listar sesiones propias
curl -sS -k "$ISSUER/api/v1/identity/sessions" \
  -H "Authorization: Bearer $ACCESS_TOKEN" | jq

# Revocar una sesión concreta (usar un sessionId que no sea el actual)
curl -sS -k -i -X DELETE "$ISSUER/api/v1/identity/sessions/ses_OTRA" \
  -H "Authorization: Bearer $ACCESS_TOKEN"

# Revocar todas menos la actual
curl -sS -k -i -X POST "$ISSUER/api/v1/identity/sessions/revoke-all" \
  -H "Authorization: Bearer $ACCESS_TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"keepCurrentSession":true}'

# Logout de la sesión actual
curl -sS -k -i -X POST "$ISSUER/api/v1/identity/logout" \
  -H "Authorization: Bearer $ACCESS_TOKEN"
```

Resultado esperado:

- `204` en revocación y logout.
- Tras el logout, `/me` con el mismo access token devuelve `401` en G1 porque la sesión está revocada.
- Un `sessionId` ajeno o inexistente devuelve `404`, no `403`.
- El refresh token de la sesión revocada ya no se canjea.

> Matiz importante: otros módulos que validen el JWT localmente seguirán aceptándolo hasta su `exp` (5 min). La revocación inmediata solo se garantiza en G1 y sobre refresh tokens.

## 8. Catálogos y permisos

```bash
curl -sS -k "$ISSUER/api/v1/identity/catalog/roles" \
  -H "Authorization: Bearer $ACCESS_TOKEN" | jq

curl -sS -k "$ISSUER/api/v1/identity/catalog/permissions" \
  -H "Authorization: Bearer $ACCESS_TOKEN" | jq
```

Resultado esperado:

- 10 roles y 3 permisos de G1.
- `catalogVersion` y `provisional: true`.
- `ETag` en la respuesta.
- Un permiso no concedido se deniega; los códigos desconocidos se tratan como no concedidos.

## 9. Personas y reset del mock

```bash
curl -sS -k "$ISSUER/api/v1/identity/mock/personas" | jq
curl -sS -k -i -X POST "$ISSUER/api/v1/identity/mock/reset"
```

Resultado esperado:

- 15 personas ficticias con sus roles, permisos, estados y etiquetas; las claves `token.*` son 4 escenarios de token y no aparecen como personas.
- `fixtureVersion` estable.
- `204` en reset y estado inicial restaurado; la operación es idempotente y no requiere token en v1.
- Fuera de `Development`/`Testing` ambos endpoints devuelven `404`.

## 10. Pruebas automatizadas

```bash
npm ci --prefix src/G1.Identity.Mock.Ui
npm run build --prefix src/G1.Identity.Mock.Ui
npm ci --prefix tests/G1.Identity.E2E
dotnet build G1.Identity.slnx -c Release
dotnet test --project tests/G1.Identity.ContractTests -c Release --no-build
dotnet test --project tests/G1.Identity.CompatibilityTests -c Release --no-build

pwsh tests/G1.Identity.E2E/bin/Release/net10.0/playwright.ps1 install chromium firefox
G1_RUN_SELECTOR_E2E=1 G1_RUN_SELECTOR_ERROR_A11Y=1 G1_PLAYWRIGHT_BROWSER=chromium \
  dotnet test --project tests/G1.Identity.E2E -c Release --no-build

pwsh -NoProfile -File scripts/test-oauth-e2e.ps1 -Browser chromium
pwsh -NoProfile -File scripts/test-oauth-e2e.ps1 -Browser firefox
```

En un runner Linux sin dependencias de navegador, añade `--with-deps` al
comando de Playwright. Para repetir la suite general con Firefox, cambia
`G1_PLAYWRIGHT_BROWSER=chromium` por `firefox`.

El arnés OAuth necesita libres los puertos de loopback `7180` y `3000`: detén
el host manual de la sección 2 antes de ejecutarlo. Prepara un certificado
HTTPS de desarrollo sin confiarlo globalmente, inicia el mock en
`https://localhost:7180` (`G1_OIDC_ORIGIN` y `G1_ME_ORIGIN`) y el callback
sintético en `https://localhost:3000`. Reinicia el mock para cada escenario
y detiene ambos procesos al terminar. No requiere cuentas externas.

Resultado esperado:

- Las suites de contrato y compatibilidad pasan; la matriz de éxito y error
  por operación de T052 está completa en [T052](../../tests/G1.Identity.ContractTests/README.md).
- La suite general omite los seis casos OAuth sin un host configurado. La
  ejecución separada exige seis éxitos por navegador: autorización con PKCE,
  refresh, revocación, las dos variantes de logout y `/me`.
- Las comprobaciones de accesibilidad del selector pasan.

## 11. Validación del contrato en CI

```bash
# Validar estructura OpenAPI 3.1 vigente e histórica
npx --yes @redocly/cli@2.83.0 lint specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
npx --yes @redocly/cli@2.83.0 lint specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml

# Comprobar copia incrustada 2.0.0, histórico 1.0.0, documento servido, Swagger, ETag/304 y CSP
bash scripts/export-openapi.sh all

# Con oasdiff 1.43.0 en PATH; también admite OASDIFF_BIN=/ruta/al/binario
bash scripts/check-openapi-2.0.sh
```

Resultado esperado: Redocly sin errores, copia/runtime 2.0.0 equivalentes al
contrato vigente, histórico 1.0.0 válido y exactamente seis diferencias
conocidas en `oasdiff`: cinco cambios intencionados y la corrección del
`401` de UserInfo. Véase [`MIGRATION-v2.md`](contracts/MIGRATION-v2.md).
Para el cierre de CI programada, consulta el [registro T056](../../docs/g1/evidencias/t056-ci-programada.md).

## 12. Criterios de aceptación cubiertos

| Criterio | Comprobación | Tareas que lo cubren |
| --- | --- | --- |
| SC-001 | Un consumidor completa la guía y obtiene `200` de `/me` en 15 minutos o menos. | T024, T058, T065 |
| SC-002 | Las 23 operaciones del contrato vigente 2.0.0 tienen ejemplo de éxito (`examples` o `x-success-example`) y error documentado, y la matriz de pruebas HTTP por esquema está completa en T052. La 1.0.0 conserva sus 19 operaciones como histórico. | T019, T052, T056 |
| SC-003 | Cambiar emisor, cliente y claves no requiere cambios en el código de negocio del consumidor (prueba de humo). | T072; T055 aporta la mitigación de proveedor |
| SC-004 | Los errores devuelven el código y esquema documentados, sin trazas ni secretos. | T018, T033, T034, T068 |
| SC-005 | El flujo Playwright pasa en Chromium en cada PR y en otro navegador en la ejecución programada. | T053, T056, T057 |
| SC-006 | El documento valida como OpenAPI 3.1 y no tiene rupturas sin versión ni nota de migración. | T020, T023, T056 |
| SC-007 | `/me` responde con p95 inferior a 200 ms en local, excluido el primer arranque. | T061 |
| SC-008 | El selector pasa las comprobaciones de accesibilidad y se usa solo con teclado. | T029, T054 |
| SC-009 | El escaneo de secretos no encuentra claves privadas, contraseñas ni tokens reales. | T006, T066 |
| SC-010 | La revocación de sesión/refresh se refleja en la siguiente validación de G1; el access token deja de aceptarse como máximo al expirar su TTL. Se miden por separado. | T026, T040, T041 |
| SC-011 | El access token usa `aud=identity-api` y el ID token `aud=client_id`; un consumidor sin esa audiencia configurada rechaza el token. | T026, T067 |
| SC-012 | UserInfo solo devuelve datos del usuario autenticado. En 2.0.0 el acceso a contactos de terceros se limita al endpoint de servicio y a los canales consentidos. | T052, T071, T086 |

### Evidencia histórica de SC-001 a SC-018 (2026-12-13)

> Se conservan los resultados históricos de la tabla. Para el recuento de
> referencia de `440c70c` (470 pruebas contractuales: 469 correctas, 0
> fallidas, T061 omitida) y la cobertura vigente, consulta la
> [matriz contractual](../../tests/G1.Identity.ContractTests/README.md).
> [T083 34/34](../../docs/g1/evidencias/t083-34-34.txt) es evidencia separada.

| SC | Estado | Evidencia / bloqueo |
| --- | --- | --- |
| SC-001 | **Parcial** | Quickstart actualizado; falta el recorrido cronometrado de 15 minutos desde un clon |
| SC-002 | **Parcial** | ContractTests 447/446/1; falta la matriz explícita por operación de la 2.0.0 |
| SC-003 | **Parcial** | CompatibilityTests 8/8; falta el proveedor real/Azure |
| SC-004 | **Parcial** | T083 34/34 contractual con A35 (cookie dedicada); falta la aceptación formal |
| SC-005 | **Parcial** | E2E Chromium/Firefox 22/6/0; `AuthorizationFlowSpecs` 6/6 contra host local con callback HTTPS local |
| SC-006 | **Cumplido** | Redocly + oasdiff 4/4 (T078) |
| SC-007 | **Cumplido en local** | T061 1/1 con `G1_ME_ORIGIN`, Bearer real y p95 medido |
| SC-008 | **Cumplido en local** | 22/6/0 con los documentos de error 400/403/503; falta la CI programada |
| SC-009 | **Cumplido** | Escaneo de secretos en CI |
| SC-010 | **Parcial** | Revocación/refresh en ContractTests; logout real en `AuthorizationFlowSpecs` y `LogoutFlowTests` 21/21 |
| SC-011 | **Parcial** | Emisión validada; `/me` con audiencia de módulo corregido a 401; cookie-only resuelto con A35 |
| SC-012 | **Parcial** | Minimización y contactos validados en T083 34/34; revisión DEV5 pendiente |
| SC-013 | **Parcial** | Cinco clientes validados; `cli_mock_spa` aislado de Production; retirada de secreto pendiente de DEV2 |
| SC-014 | **Parcial** | Una audiencia/scope por emisión; T083 34/34; aceptación formal pendiente |
| SC-015 | **Cumplido** | Permisos explícitos; sin deducción por roles |
| SC-016 | **Parcial** | Tres endpoints con esquema/auditoría; T083 34/34; aceptación formal pendiente |
| SC-017 | **Parcial** | Servicio sin `sid` y rechazo en endpoints de usuario; `/me` 403 corregido; cookie-only resuelto con A35 |
| SC-018 | **Cumplido** | `openapi.v1.yaml` + `openapi.v2.yaml`; T078 |

## 13. Problemas frecuentes

| Síntoma | Causa probable | Acción |
| --- | --- | --- |
| `401` inmediato tras canjear el código | Reloj desajustado o `code_verifier` incorrecto | Sincronizar reloj; regenerar verifier/challenge. |
| `invalid_grant` al canjear | Código ya usado, caducado o `redirect_uri` distinta | Repetir el flujo con una URI exacta. |
| La revocación falla con `ExecuteUpdate` | Falta `DisableBulkOperations()` | Añadirlo en la configuración de OpenIddict. |
| Las sesiones desaparecen | Reinicio del mock o reset | Es el comportamiento esperado de InMemory. |
| Swagger UI no carga | Entorno distinto de Development/Testing | Arrancar en Development o habilitar la UI solo para pruebas. |
| Playwright no encuentra el navegador | Navegadores no instalados | Ejecutar `playwright.ps1 install`. |
| El selector no aparece | Ya hay cookie de persona o `mock_persona` válido | Borrar cookies o usar una ventana privada. |

## 14. Qué no valida esta guía

- El servidor OAuth real de la fase B.
- El registro real, contraseñas, verificación, recuperación o 2FA.
- La persistencia relacional, migraciones o copias de seguridad.
- La revocación inmediata de access tokens JWT en módulos externos.
- La matriz definitiva de audiencias (D-016), el modo BFF/SPA (D-001) ni la política de consentimiento de producción (D-012) en la 1.0.0.

## 15. Contrato 2.0.0 vigente (G1.md v1.1)

> **Estado**: el host publica el contrato **2.0.0** en `/openapi/v1.json` y
> registra clientes intergrupales, G1.Smart y los tres endpoints de la 2.0.0.
> DEV2 aceptó T083 con **34/34** en `440c70c`; las decisiones abiertas
> se cierran por separado. Los comandos de esta sección validan el
> contrato y el runtime publicados.

```bash
# Validar el contrato vigente
npx --yes @redocly/cli@2.83.0 lint \
  specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml

# Comparar con la 1.0.0 histórica usando oasdiff 1.43.0
bash scripts/check-openapi-2.0.sh

# Comprobar que las rutas siguen en /api/v1/identity
grep -nE "^  /api/v1/identity" \
  specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml
```

Resultado esperado:

- Redocly valida OpenAPI 3.1 vigente e histórico.
- `oasdiff` exige las seis diferencias documentadas en [`MIGRATION-v2.md`](contracts/MIGRATION-v2.md).
- El documento servido por `/openapi/v1.json` declara `info.version=2.0.0`; las rutas no cambian a `/api/v2`.

## 16. Clientes, audiencias y permisos de la 2.0.0

| Cliente | Tipo | Flujo | Audiencia | Scope |
| --- | --- | --- | --- | --- |
| `g2-web` | Público | Authorization Code + PKCE S256 | `deportiva-api` | `deportiva.api` |
| `g3-web` | Público | Authorization Code + PKCE S256 | `socios-api` | `socios.api` |
| `g4-web` | Público | Authorization Code + PKCE S256 | `g4-api` | `g4.api` |
| `g3-service` | Confidencial | Client Credentials | `identity-api` | `identity.api` |
| `g4-service` | Confidencial | Client Credentials | `identity-api`, `deportiva-api`, `socios-api` | `identity.api`, `deportiva.api`, `socios.api` |

Los clientes web usan `token_endpoint_auth_method=none`, no tienen secreto y no reciben refresh tokens. `cli_mock_spa` sigue siendo un fixture interno del mock y no se usa en G2/G3/G4.

Permisos de servicio exactos:

- `g3-service` → `identity-api`: `identity.users.verify`.
- `g4-service` → `identity-api`: `identity.contacts.read`.
- `g4-service` → `deportiva-api`: `deportiva.scope.read`, `deportiva.integration.read`.
- `g4-service` → `socios-api`: `socios.quota.status.read`, `socios.events.read`, `socios.recipients.resolve`.

## 17. Probar los endpoints intergrupales (runtime 2.0.0)

> El runtime 2.0.0 publica los clientes, G1.Smart y los tres endpoints
> intergrupales. La matriz vigente de T083 es **34/34**
> ([evidencia](../../docs/g1/evidencias/t083-34-34.txt)), incluida la cookie de sesión
> dedicada A35. T083 quedó cerrada; el detalle técnico está documentado en
> [`analisis-me-cookie-sid.md`](../../docs/g1/analisis-me-cookie-sid.md).

### Obtener `G3_SERVICE_TOKEN`, `G4_SERVICE_TOKEN` y `TUTOR_TOKEN`

Los secretos de servicio no se guardan en el repositorio. Arranca el host con dos
secretos de prueba (los índices corresponden a `appsettings.Development.json`):

```bash
export Identity__IntegrationClients__ServiceClients__0__ClientSecret='<secreto-g3-service>'
export Identity__IntegrationClients__ServiceClients__1__ClientSecret='<secreto-g4-service>'
dotnet run --project src/G1.Identity.Mock/G1.Identity.Mock.csproj --configuration Release
```

```bash
G3_SERVICE_TOKEN=$(curl -sS -k -X POST "https://localhost:7180/connect/token" \
  -d grant_type=client_credentials -d client_id=g3-service \
  -d client_secret="$Identity__IntegrationClients__ServiceClients__0__ClientSecret" \
  -d scope=identity.api | jq -r .access_token)

G4_SERVICE_TOKEN=$(curl -sS -k -X POST "https://localhost:7180/connect/token" \
  -d grant_type=client_credentials -d client_id=g4-service \
  -d client_secret="$Identity__IntegrationClients__ServiceClients__1__ClientSecret" \
  -d scope=identity.api | jq -r .access_token)
```

Para `TUTOR_TOKEN`, repite el flujo PKCE de la sección 4 con estos cambios:

- `CLIENT_ID=g3-web`.
- `REDIRECT_URI=https://localhost:5173/auth/callback`.
- `SCOPE='openid profile identity.api'`.
- Persona `tutor.familiar` (`usr_tutor_familiar`).

Conserva el `access_token` resultante en `TUTOR_TOKEN`. No uses `cli_mock_spa` para
los contratos intergrupales.

### Verificación (G3)

```bash
curl -sS -k "https://localhost:7180/api/v1/identity/users/usr_member_active/verification" \
  -H "Authorization: Bearer $G3_SERVICE_TOKEN" | jq
```

Resultado esperado: `200 {userId, status}` o `404 USER_NOT_FOUND`; sin perfil ni contacto.

### Delegación (G2/G3)

```bash
curl -sS -k "https://localhost:7180/api/v1/identity/me/delegations/usr_player_minor" \
  -H "Authorization: Bearer $TUTOR_TOKEN" | jq
```

Resultado esperado: `200 {subjectUserId, status, modules}` o `404 DELEGATION_NOT_FOUND`. No se envía `guardianUserId`; el actor es el `sub`.

### Contactos (G4)

```bash
curl -sS -k -X POST "https://localhost:7180/api/v1/identity/contacts/lookup" \
  -H "Authorization: Bearer $G4_SERVICE_TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"purpose":"club-notification","userIds":["usr_member_active"]}' | jq
```

Resultado esperado: `items` solo con canales `verified=true` y `consentedAt`; ninguna persona sin canal autorizado. Entre 1 y 100 `userIds`; más de 100 devuelve `400 INVALID_REQUEST`.

## 18. Diferencias con la 1.0.0 y runtime

| Tema | 1.0.0 histórica | 2.0.0 vigente |
| --- | --- | --- |
| Refresh tokens | Sí, con `offline_access` | No para clientes intergrupales |
| Audiencia | `identity-api` provisional | Matriz de cuatro audiencias, una por token |
| Permisos | Matriz rol-permiso | Concesiones explícitas; roles sin permisos |
| Errores | `identity.*` en todos los endpoints | `identity.*` se conserva en endpoints existentes; los tres contratos intergrupales usan `INVALID_REQUEST`, `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, `DELEGATION_NOT_FOUND`, `NOT_FOUND` y `RATE_LIMITED` |
| Contactos | Sin endpoint de terceros | `POST /contacts/lookup` con consentimiento |
| Cookie de sesión | Sí | Se conserva para endpoints de usuario |

El runtime publica la 2.0.0 en `/openapi/v1.json`; incluye clientes, G1.Smart y los tres endpoints intergrupales. T083 está cerrada tras la aceptación de DEV2 sobre `440c70c` con **34/34**, incluida la cookie dedicada A35. Las pruebas históricas de la 1.0.0 se conservan y no se debilitan.
