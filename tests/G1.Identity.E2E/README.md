# Pruebas E2E del selector de personas

Las pruebas de T054/T070 ejecutan el selector React real en Chromium. Los casos
aislados usan Vite en desarrollo y en vista previa del build. Los casos de
entrega al host usan Kestrel en `Testing` por HTTPS local. Cada caso abre un
contexto de navegador nuevo. axe-core se instala solo en este proyecto de
pruebas e inyecta su análisis WCAG 2.1 AA en Playwright.

## Ejecutar desde la raíz

Con Node.js LTS, npm, .NET SDK `10.0.405` y PowerShell:

```powershell
npm ci --prefix src/G1.Identity.Mock.Ui
npm run build --prefix src/G1.Identity.Mock.Ui
npm ci --prefix tests/G1.Identity.E2E
dotnet build tests/G1.Identity.E2E
pwsh tests/G1.Identity.E2E/bin/Debug/net10.0/playwright.ps1 install chromium
$env:G1_RUN_SELECTOR_E2E = '1'
dotnet test --project tests/G1.Identity.E2E/G1.Identity.E2E.csproj --no-build --filter-class '*AccessibilitySpecs'
dotnet test --project tests/G1.Identity.E2E/G1.Identity.E2E.csproj --no-build --filter-class '*TokenStorageSpecs'
```

Las suites requieren `G1_RUN_SELECTOR_E2E=1`, que también establece el
workflow de DEV5. Con esa variable activa, una dependencia ausente hace fallar
la ejecución. El arnés de Kestrel usa el `dist` generado arriba en un directorio
web temporal; no requiere un certificado de desarrollo instalado.
Si los artefactos de .NET se generan fuera del repositorio, define también
`$env:G1_SELECTOR_REPO_ROOT = (Get-Location).Path` desde la raíz.

## Cobertura y límites

- **T054:** axe-core comprueba el selector, incluida la lista en carga, vacía,
  con error y recuperada, en escritorio y a 320 px. El teclado comprueba
  etiquetas, ayudas, orden y visibilidad de foco, selección y reintento.
  Las respuestas de listado se interceptan según el contrato. Se realizó
  un recorrido exploratorio del selector con NVDA; queda pendiente la lectura
  manual de las páginas de error del host.
- **T070, selector aislado:** la demo y el build sin contexto mantienen
  `localStorage`, `sessionStorage` y las cookies vacíos. El build sin contexto
  no ofrece la continuación. Ninguno llama a autorización o canje.
- **T070, entrega al host:** el arnés prepara un request token privado en el
  almacén de OpenIddict y lo vincula con el binder real. Registra el listado,
  las personas y el esquema de cookies del mock para esta prueba. Se comprueba
  el `400` sin cookie de flujo y el POST nativo con los cuatro campos del
  contrato. Una persona activa recibe `303` y cookie de sesión del servidor;
  Chromium navega por GET a `/connect/authorize`. Una persona bloqueada recibe
  `403` sin sesión. En ambos casos el almacenamiento web sigue vacío.

El arnés termina en la entrega a `/connect/authorize`: no genera una
autorización OAuth ni simula el destino del `303`. El `Program` actual todavía
no registra la persistencia ni el listado de personas. El inicio OAuth, PKCE,
el callback y el canje necesitan la integración de DEV2. `GET
/api/v1/identity/me` ya está implementado y cubierto por las pruebas de
contrato; el recorrido E2E necesita un host que lo monte y comparta el almacén
de sesiones. El caso `503` por ausencia del validador se cubre en
`SelectorInfrastructureTests`.

## Accesibilidad de errores del host (T054)

`HostedSelectorErrorDocumentIsAccessible` prueba Kestrel en `Testing` sin
interceptar sus respuestas. `SelectorHostFixture` arranca el backend
referenciado por el proyecto E2E; usa el de la rama actual. La CI habitual
no habilita estos tres casos. Con el build Release preparado:

```powershell
$env:G1_RUN_SELECTOR_E2E = '1'
$env:G1_RUN_SELECTOR_ERROR_A11Y = '1'
dotnet test --project tests/G1.Identity.E2E/G1.Identity.E2E.csproj -c Release --no-build `
  --filter-method '*HostedSelectorErrorDocumentIsAccessible'
```

| Respuesta real | Cómo se provoca |
| --- | --- |
| `400` | Se abre la URL del selector sin la cookie de flujo. |
| `403` | Se elige `user.locked`; `Tab` mueve el foco a Continuar y `Enter` confirma mediante el POST nativo. |
| `503` | Se abre la URL con contexto válido y su cookie, en un host de prueba sin el build publicado. |

Cada caso exige primero el estado esperado, `Cache-Control: no-store`,
correlación y cabeceras de seguridad, incluida la CSP. Antes de ejecutar
axe-core, exige un cuerpo `text/html` no vacío con `lang="es"`, título,
`main`, `h1` y una instrucción visible de recuperación: reiniciar el acceso
(`400`), elegir otra persona (`403`) o volver a intentarlo más tarde (`503`).
El arnés carga axe sin desactivar la CSP y exige cero infracciones de WCAG
2.1 AA y que la regla de contraste pase.

El 3 de diciembre de 2026, Chromium registró **3 aprobadas, 0 fallidas,
0 omitidas**. Consulta la [regresión Release](../../docs/g1/validacion-dev5.md#regresión-release).

### Lectura manual con NVDA (Windows)

1. Inicia NVDA en una sesión de escritorio y, si vas a transcribir los
   anuncios, abre el Visualizador de voz de NVDA.
2. Desde la raíz, con el build Release y Chromium instalados (no uses
   `playwright install --only-shell`), ejecuta:

   ```powershell
   $env:G1_RUN_SELECTOR_E2E = '1'
   $env:G1_RUN_SELECTOR_ERROR_A11Y = '1'
   $env:G1_PAUSE_SELECTOR_ERROR_A11Y = '1'
   $env:PWDEBUG = '1'
   try {
       dotnet test --project tests/G1.Identity.E2E/G1.Identity.E2E.csproj -c Release --no-build `
         --filter-method '*HostedSelectorErrorDocumentIsAccessible'
   } finally {
       Remove-Item Env:G1_PAUSE_SELECTOR_ERROR_A11Y, Env:PWDEBUG -ErrorAction SilentlyContinue
   }
   ```

3. El arnés realiza la navegación de la tabla y deja abierto cada documento
   HTTP real. Cambia a la ventana de Chromium (el Inspector queda aparte).
   En modo exploración, usa `NVDA+T` para el título; `Ctrl+Inicio` y `D` para
   localizar la región principal; vuelve al inicio y usa `1` para el
   encabezado de nivel 1. Lee el mensaje desde el encabezado con `Flecha abajo`
   y comprueba el orden y el foco con `Tab` si hay controles. En `403` no
   recargues: la página es la respuesta a un POST.
4. Anota fecha, HEAD, versión de NVDA y Chromium, estado HTTP, anuncios y
   observaciones de teclado. Pulsa **Resume** en el Inspector para pasar al
   siguiente caso. El resultado automatizado y el registro NVDA son
   evidencias distintas.

| HTTP | Evidencia manual que debe registrarse | Estado |
| --- | --- | --- |
| `400` | Título, región principal, `h1`, indicación de reiniciar el acceso y foco | Pendiente |
| `403` | Título, región principal, `h1`, indicación de elegir otra persona y foco | Pendiente |
| `503` | Título, región principal, `h1`, indicación de reintentar más tarde y foco | Pendiente |

La comprobación exploratoria previa con NVDA cubrió solo el selector.

## Flujo OAuth con proveedor externo (T053/T070)

`AuthorizationFlowSpecs` usa un proveedor real de DEV2 por HTTPS local.
El proceso del proveedor sirve el build de DEV5 desde `wwwroot/selector`,
mapea el listado de DEV3 y registra `cli_mock_spa` con
`https://localhost:3000/callback`. La composición temporal usó DEV2 `e34a82f`
(PR #17), los cambios de DEV1 `9e31285` (PR #19), el selector `14636b3` y
`MapMockPersonaEndpoints()` de DEV3 (`43f197e`, incluido en DEV2). Se tomó
el binder publicado por DEV1: conserva la búsqueda por referencia usada por
DEV2 y guarda el retorno validado. El callback de prueba solo devuelve `200`.

El host de `G1_ME_ORIGIN` debe validar los access tokens del proveedor y
compartir el almacén de sesiones de G1. El caso de `/me` no simula esa
integración: si la variable está configurada y el endpoint devuelve `404` o no
reconoce la sesión, la prueba falla.

Publica `dist` en `wwwroot/selector` de la copia temporal. Para mismo origen,
sirve proveedor y callback en `https://localhost:3000`. Para orígenes distintos,
sirve el proveedor en `https://localhost:7180` y el cliente HTTPS por separado
en el puerto `3000`. `Identity__Issuer` y `G1_OIDC_ORIGIN` deben coincidir con
el origen del proveedor; el callback sigue en `3000`. Desde DEV5, compila y
ejecuta un método por cada arranque nuevo del proveedor:

```powershell
dotnet build tests/G1.Identity.E2E/G1.Identity.E2E.csproj -c Release
$env:G1_RUN_SELECTOR_E2E = '1'
$env:G1_OIDC_ORIGIN = 'https://localhost:3000'
$env:G1_ME_ORIGIN = 'https://localhost:7180'
dotnet tests/G1.Identity.E2E/bin/Release/net10.0/G1.Identity.E2E.dll `
  -method '*HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage'
```

Usa como `G1_ME_ORIGIN` el origen HTTPS de loopback del host que monta `/me`,
sin ruta, query, fragmento ni userinfo; puede coincidir con el proveedor si ese
host también sirve la API. Repite el comando con cada método de la tabla y un
proveedor recién arrancado. Cada caso abre un contexto de Chromium distinto,
pero el límite del proveedor es compartido: 5 peticiones de autorización y
10 de token por minuto. Un `429` no equivale a `invalid_grant`. Sin
`G1_RUN_SELECTOR_E2E=1` o sin `G1_OIDC_ORIGIN` se omiten los casos de
`AuthorizationFlowSpecs`. Si solo falta `G1_ME_ORIGIN`, se omite el caso de
`/me`. Los tokens quedan en memoria del arnés de prueba.

| Método | Resultado en la composición temporal o criterio del caso |
| --- | --- |
| `HostedSelectorContinuesAuthorizationWithS256WithoutBrowserTokenStorage` | Aprobado: POST del selector, callback, `state`, firma y `nonce` validados con JWKS, canje PKCE S256 `200` y código reutilizado `400 invalid_grant`. Solo cookies del servidor y almacenamiento web vacío. |
| `RefreshRotationRejectsPreviousToken` | Aprobado: refresh `200` con sucesor distinto y rechazo del anterior `400 invalid_grant`. |
| `RevocationRejectsActiveRefreshToken` | Aprobado: `POST /connect/revoke` respondió `200` con exactamente cero bytes y el refresh posterior devolvió `400 invalid_grant`. |
| `LogoutClearsSessionAndRejectsRefreshToken` | Criterio con DEV2 `774c0f4`: el GET muestra el formulario y permite renovar antes de confirmar. El POST sin antiforgery se rechaza; con el contexto real devuelve `204` sin retorno o `302` con `Location` registrada y `state` intacto. Se elimina la cookie de sesión y el refresh activo devuelve `400 invalid_grant`. |
| `HostedSelectorAccessTokenReadsCurrentIdentityAndRejectsRevokedSession` | Criterio con `G1_ME_ORIGIN`: `401 identity.session.required` sin credencial, `200` con Bearer (`userId`, `sessionId`, `authenticatedAt`, `expiresAt` y `Cache-Control: no-store`), `204` en el logout de la API y `401 identity.session.invalid` con el mismo token. Sin `G1_ME_ORIGIN`: omitido. |

En la composición temporal anterior, los cuatro flujos OAuth dieron
**4 aprobadas, 0 fallidas, 0 omitidas por escenario**. El resultado histórico
de logout correspondía al POST directo; no acredita el protocolo de
confirmación de `774c0f4`. Para ejecutar sus dos variantes en arranques
separados, sustituye el filtro `-method` del ejemplo por:

```powershell
-preEnumerateTheories -displayName '*LogoutClearsSessionAndRejectsRefreshToken(redirectAfterLogout: True)'
-preEnumerateTheories -displayName '*LogoutClearsSessionAndRejectsRefreshToken(redirectAfterLogout: False)'
```

`True` envía el retorno registrado y verifica `302`; `False` usa la sesión
del navegador sin URI de retorno y verifica `204`. El caso de `/me` requiere
además `G1_ME_ORIGIN`; sin esa variable se omite con motivo explícito y T053
sigue abierta.

En una comprobación exploratoria separada en Chromium, `Tab`, `ArrowDown`,
`Tab` y `Enter` completaron el selector alojado. El HTML del formulario
conservó `form-action 'self'` en mismo origen y añadió únicamente
`https://localhost:3000` entre orígenes. El POST devolvió `303` con
`form-action 'self'` en ambos casos y Chromium llegó al callback `200`
sin errores de `form-action`. La misma comprobación obtuvo `404` en
`/api/v1/identity/me` con Bearer real en ambos escenarios; ese resultado es
histórico del host temporal y no describe el endpoint de la rama. T053 y T061
siguen pendientes del recorrido completo y de la medición, respectivamente.
