# Host integrado G1: reproducción y validación conjunta

Estado: **rama local de integración DEV1, no publicada**. No sustituye al contrato
`openapi.v1.yaml` (1.0.0) ni ratifica los acuerdos intergrupales.

- Rama: `dev1/integracion-g1-pr17`
- Base común: `origin/001-g1-identidad-contrato-mock` (`f7e79bd`)
- Contenido: PR11 (DEV5) + T030 + T056 + PR17 (DEV2) + montaje de endpoints de
  identidad y fixtures del selector en el host real.

## Requisitos

- .NET SDK `10.0.404`.
- Node.js LTS y npm (solo para compilar el selector; el host en ejecución no usa Node).
- Navegadores de Playwright (`chromium`, `firefox`) instalados.
- Certificado HTTPS de desarrollo confiable (`dotnet dev-certs https`).

## Compilar y publicar desde un checkout limpio

```bash
npm ci --prefix src/G1.Identity.Mock.Ui
npm run build --prefix src/G1.Identity.Mock.Ui
npm ci --prefix tests/G1.Identity.E2E
dotnet restore G1.Identity.slnx
dotnet build G1.Identity.slnx --configuration Release --no-restore
dotnet publish src/G1.Identity.Mock/G1.Identity.Mock.csproj \
  --configuration Release --no-restore --output ./artefacto
```

`scripts/build-selector.sh` hace los dos primeros pasos y copia `dist` a
`src/G1.Identity.Mock/wwwroot/selector`. El destino `wwwroot/selector` está ignorado
por Git y no se versiona.

## Arrancar el host

```bash
ASPNETCORE_ENVIRONMENT=Testing \
ASPNETCORE_URLS=https://localhost:7180 \
dotnet ./artefacto/G1.Identity.Mock.dll
```

El selector y los fixtures mock solo están disponibles en `Development`/`Testing`.
En `Production` el selector y `/api/v1/identity/mock/*` devuelven `404`, mientras
`/api/v1/identity/me` sigue existiendo y devuelve `401` sin credenciales.

Comprobaciones rápidas:

```bash
curl -k https://localhost:7180/.well-known/openid-configuration
curl -k https://localhost:7180/identity-ui/index.html
curl -k "https://localhost:7180/api/v1/identity/mock/personas?page=1&pageSize=100"
curl -k https://localhost:7180/api/v1/identity/me   # 401 identity.session.required
```

## DEV5: T053, T057 y T061

Con el host anterior en marcha:

```bash
export G1_RUN_SELECTOR_E2E=1
export G1_PLAYWRIGHT_BROWSER=chromium
export G1_OIDC_ORIGIN=https://localhost:7180
export G1_ME_ORIGIN=https://localhost:7180

dotnet test tests/G1.Identity.E2E/G1.Identity.E2E.csproj -c Release --no-build \
  --filter "FullyQualifiedName~AuthorizationFlowSpecs"

# T061 (rendimiento de /me con Bearer real)
dotnet test tests/G1.Identity.ContractTests/G1.Identity.ContractTests.csproj -c Release --no-build \
  --filter "FullyQualifiedName~PerformanceTests"
```

Para T061 hay que aportar un access token recién emitido:

```bash
export G1_ME_ACCESS_TOKEN="<access_token>"
export G1_ME_USER_ID="usr_coach_ana"
```

Si el certificado de desarrollo no está en el almacén de confianza del proceso,
exportarlo y apuntar `SSL_CERT_FILE`:

```bash
dotnet dev-certs https -ep /tmp/devcert.pem --format PEM --no-password
SSL_CERT_FILE=/tmp/devcert.pem dotnet test ...
```

### Límite de autorizaciones

`/connect/authorize` tiene un límite contractual de **5 peticiones por minuto**.
Cada caso E2E de autorización consume varias. Para ejecutar los seis casos juntos
sin `429`, reiniciar el host antes de cada caso o usar hosts separados. El límite
no se eleva en el código.

## DEV2/DEV4: logout conjunto

El flujo real se puede recorrer con `curl` (cookie jar + PKCE S256):

1. `GET /connect/authorize` con `client_id=cli_mock_spa`, `redirect_uri=https://localhost:3000/callback`,
   `scope=openid profile identity.api offline_access` y `code_challenge_method=S256`.
2. Seguir el `303` del selector y el `302` del proveedor hasta el callback con `code`.
3. `POST /connect/token` con `grant_type=authorization_code` y `code_verifier` (sin secreto).
4. `GET /api/v1/identity/me` con `Authorization: Bearer` devuelve `200` y `sessionId`.
5. `POST /api/v1/identity/logout` con el mismo Bearer devuelve `204`; después `/me`
   devuelve `401 identity.session.invalid` y el refresh token devuelve `invalid_grant`.
6. `GET /connect/logout` con y sin `id_token_hint` muestra la confirmación con
   antiforgery; el `POST` confirma y revoca solo la sesión seleccionada.

Resultados obtenidos en la integración (host publicado en `Testing`):

- PKCE S256, canje y `/me`: correcto.
- Rotación de refresh: el token anterior deja de ser válido.
- Revocación explícita (`/connect/revoke`): el refresh activo deja de canjearse.
- Logout con `id_token_hint`: `302` al `post_logout_redirect_uri` con `state`.
- Logout sin `id_token_hint`: `204` y cookie de sesión eliminada.
- Los seis casos `AuthorizationFlowSpecs` pasan contra el host real.

## Validaciones contractuales

```bash
bash scripts/export-openapi.sh check
npx --yes @redocly/cli@2.83.0 lint specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml
oasdiff breaking <base-openapi.v1.yaml> specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml
git diff --check
```

`oasdiff` debe informar `No changes detected`: la implementación no modifica el
contrato 1.0.0.

## Pruebas omitidas por defecto y cómo habilitarlas

- `PerformanceTests.CurrentIdentityP95IsBelow200MillisecondsAfterWarmup` (T061):
  requiere `G1_ME_ORIGIN`, `G1_ME_ACCESS_TOKEN` y `G1_ME_USER_ID`.
- `AccessibilitySpecs.HostedSelectorErrorDocumentIsAccessible` (400/403/503):
  requiere `G1_RUN_SELECTOR_E2E=1` y `G1_RUN_SELECTOR_ERROR_A11Y=1`.
- `AuthorizationFlowSpecs.*` (6 casos): requieren `G1_OIDC_ORIGIN` y
  `G1_RUN_SELECTOR_E2E=1`; el caso de `/me` requiere además `G1_ME_ORIGIN`.

## Bloqueos vigentes

- No se publica ni fusiona ninguna rama por instrucción expresa.
- El contrato 2.0.0 no se ratifica: falta `G1.md` v1.1 y los acuerdos originales
  aprobados. `docs/g1/integracion-oauth-intergrupal.md` los referencia, pero el
  archivo no está disponible en el repositorio ni en el entorno local.
- La evidencia de `schedule`/cron requiere la rama por defecto `main`; no se
  modifica unilateralmente.
