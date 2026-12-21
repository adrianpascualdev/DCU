# Selector de personas de prueba de G1

Proyecto React 19, TypeScript estricto y Vite. Desde esta carpeta, con Node.js LTS:

```sh
npm ci
npm run typecheck
npm run build
npm run dev
```

Abre la URL local que muestra Vite. En `npm run dev` se usa solo el ejemplo de
personas de OpenAPI para probar la selección con teclado, sin backend. La acción
«Probar selección» confirma el nombre elegido; no inicia sesión. El ejemplo no
se incluye en `dist/`.

## Ejecución en el host

Genera `dist` antes de compilar el host de G1 para que su build copie los
archivos a `wwwroot/selector`. Desde la raíz también puedes ejecutar
[`scripts/build-selector.sh`](../../scripts/build-selector.sh).
En `Development` y `Testing`, el host monta el documento en
`/identity/select-persona` y los assets en `/identity-ui`.

El build consulta `GET /api/v1/identity/mock/personas` del mismo origen.
Solicita la primera página con el máximo contractual (100), suficiente para
las 15 personas de fase A. Muestra el nombre y usa la clave. Si recibe el
contexto del host en `#root`, habilita **Continuar** y envía un formulario
nativo a `POST /identity/select-persona`. El host reanuda `/connect/authorize`
mediante un `303`. El build aislado, sin ese contexto, oculta la acción.

El host integrado registra el proveedor OAuth, la persistencia y el listado de
personas. El selector no fija un `client_id`: reenvía en el POST nativo el
recibido del host (`g2-web`, `g3-web` o `g4-web`) sin añadir
`offline_access`, `refresh_token` ni secretos. La prueba de entrega y el flujo
OAuth real están documentados en el
[README E2E](../../tests/G1.Identity.E2E/README.md#flujo-oauth-con-proveedor-externo-t053t070).

La UI no canjea códigos ni almacena tokens. Usa componentes Bootstrap y
tokens visuales locales mientras no esté disponible `myadmon-theme`.

## Textos del selector

Los componentes consumen el catálogo en castellano
[`SelectorMessages.resx`](src/localization/SelectorMessages.resx). Vite
lo incluye como texto en el build. El arranque valida el catálogo y, si
es inválido, muestra un aviso en castellano y deja el diagnóstico en la
consola del navegador.
