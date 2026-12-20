# Consulta a DEV2 — scopes de `g2-web`: `identity.api` frente a `deportiva.api`

- **Fecha**: 2026-12-16
- **Rama local**: `dev1/fix-logout-cookie-dedicada` (sin publicar)
- **Estado**: **respondida por DEV2 (2026-12-20)**: Opción A confirmada. `g2-web` mantiene exclusivamente `openid profile deportiva.api`, sin `identity.api` mientras D-019 siga pendiente.
- **Referencia técnica**: [`analisis-g2-web-scopes.md`](./analisis-g2-web-scopes.md)

## Contexto verificado

En la integración local hay una discrepancia entre contrato/especificación y
runtime/guía:

- `specs/001-g1-identidad-contrato-mock/spec.md` y
  `contracts/openapi.v2.yaml` (`x-oauth-clients`) permiten que `g2-web`
  solicite `identity.api` además de su scope de módulo.
- `src/G1.Identity.Mock/Fixtures/IntegrationClients.cs`,
  `src/G1.Identity.Mock/appsettings.Development.json`,
  `src/G1.Identity.Mock/integrationclients.testing.json` y
  `docs/g1/integracion-oauth-intergrupal.md` excluyen `identity.api` para
  `g2-web`.

No se ha modificado ningún contrato, configuración ni prueba para ocultar la
discrepancia.

## Consulta concreta

Se solicita a DEV2 confirmación expresa de una de estas dos opciones:

**Opción A — `g2-web` solo puede usar `deportiva.api`**
1. Confirmar que G2 no necesita llamar a `/api/v1/identity/me`, delegación u
   otros endpoints de identidad con su propio `client_id`.
2. DEV1 retirará `identity.api` de `x-oauth-clients[g2-web]` y del texto
   genérico de `scope` de `/connect/authorize` en la propuesta 2.0.0, y
   añadirá una prueba de rechazo `g2-web + identity.api`.
3. Se mantienen sin cambios el runtime y la guía OAuth.

**Opción B — `g2-web` puede solicitar `identity.api` en un flujo separado**
1. Confirmar que el acuerdo intergrupal autoriza a G2 a obtener un token con
   `aud=identity-api` y scope `identity.api` sin combinar dos scopes de recurso
   en el mismo token.
2. DEV1 añadirá `identity.api` a `WebClientScopes[g2-web]` y a las
   configuraciones `appsettings.Development.json` e
   `integrationclients.testing.json`, actualizará
   `docs/g1/integracion-oauth-intergrupal.md` y añadirá la prueba de emisión
   con audiencia `identity-api`.
3. El contrato 2.0.0 no requiere cambio por esta opción.

## Recomendación DEV1

Si G2 necesita `/me` o delegación con su propio cliente, se recomienda la
**Opción B**, que alinea el runtime con la especificación y evita modificar el
contrato. Si G2 no debe solicitar `identity.api`, debe aplicarse la **Opción A**
y reflejarlo también en la especificación.

## Respuesta solicitada

Indicar opción A o B y, si aplica, cualquier restricción adicional de scopes o
audiencias. Hasta recibir respuesta no se integrará ningún cambio de scopes en
la rama definitiva.
