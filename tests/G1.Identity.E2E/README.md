# Pruebas E2E del selector de personas

Las pruebas de T054/T070 ejecutan el selector React real en Chromium. Los casos
aislados usan Vite en desarrollo y en vista previa del build. Los casos de
entrega al host usan Kestrel en `Testing` por HTTPS local. Cada caso abre un
contexto de navegador nuevo. axe-core se instala solo en este proyecto de
pruebas e inyecta su análisis WCAG 2.1 AA en Playwright.

## Ejecutar desde la raíz

Con Node.js LTS, npm, .NET SDK `10.0.404` y PowerShell:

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
  Las respuestas de listado se interceptan según el contrato. Sigue pendiente
  auditar las páginas de error propias del host y hacer un recorrido manual
  con lector de pantalla.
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
el callback y el canje necesitan la integración de DEV2; `/api/v1/identity/me`
necesita también su endpoint. El caso `503` por ausencia del validador se
cubre en `SelectorInfrastructureTests`.
