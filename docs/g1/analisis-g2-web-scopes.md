# Análisis de scopes de `g2-web` — `identity.api` frente a `deportiva.api`

- **Fecha**: 2026-12-16
- **Estado**: **resuelto por DEV2 (2026-12-20)**: se aplica la Opción A. `g2-web` mantiene exclusivamente `openid profile deportiva.api`, sin `identity.api` mientras D-019 siga pendiente; contrato 2.0.0 y especificación alineados.
- **Motivo**: requiere confirmación de DEV2 antes de alinear contrato, registro y guía.

## 1. Discrepancia detectada

El contrato normativo y la especificación permiten que `g2-web` solicite
`identity.api`, mientras que el registro en runtime y la guía de integración
OAuth solo le permiten `deportiva.api`.

| Fuente | `g2-web`: scopes de recurso declarados | Trata `identity.api` |
| --- | --- | --- |
| `specs/001-g1-identidad-contrato-mock/spec.md` (tabla de clientes y párrafo siguiente) | `deportiva.api` por defecto; los clientes web pueden solicitar además `identity.api` | Permitido |
| `specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml` (`x-oauth-clients`, `g2-web.scopes`) | `openid, profile, email, identity.api, deportiva.api` | Permitido |
| `contracts/openapi.v2.yaml` (parámetro `scope` de `/connect/authorize`) | «un scope de recurso permitido al cliente (su API o `identity.api`)» | Permitido |
| `src/G1.Identity.Mock/Fixtures/IntegrationClients.cs` (`WebClientScopes`) | `deportiva.api` | **Excluido** |
| `src/G1.Identity.Mock/appsettings.Development.json` (`WebClients[g2-web].Scopes`) | `deportiva.api` | **Excluido** |
| `src/G1.Identity.Mock/integrationclients.testing.json` (`WebClients[g2-web].Scopes`) | `deportiva.api` | **Excluido** |
| `docs/g1/integracion-oauth-intergrupal.md` (tabla y regla de clientes web) | `deportiva.api`; «`g2-web` no puede solicitar `identity.api`» | **Excluido** |
| `docs/g1/guia-consumo-identidad.md` (consumo 2.0.0) | Ejemplo con `deportiva.api`; ya advierte de la discrepancia y pide alinear a DEV1/DEV2 | Discrepancia señalada |
| `docs/g1/validacion-dev5.md` (dependencia externa de audiencias) | Señala que `identity.api` para `g2-web` figura en OpenAPI y falta en la guía del host | Discrepancia señalada |

## 2. Efecto en runtime

`IntegrationClients.InitializeAsync` registra cada cliente web con los scopes
de `appsettings.Development.json` / `integrationclients.testing.json` y
`WebClientScopes` impone la lista permitida. En el host integrado, `g2-web`
solo tiene permiso de scope `deportiva.api`.

Consecuencias:

- `g2-web` obtiene tokens con audiencia `deportiva-api` y scope `deportiva.api`.
- Si `g2-web` necesita llamar a `/api/v1/identity/me`, a la delegación de tutor o
  a otro endpoint de identidad, no puede obtener un token con `identity.api`
  usando su propio `client_id` en el estado actual.
- Las pruebas existentes no fijan la decisión para `g2-web` + `identity.api`:
  `IntegrationAuthorizationTests` prueba `g2-web` + `deportiva.api` y rechazos
  de `socios.api`/`offline_access`, pero no `identity.api`; `ClientRegistryContractTests`
  comprueba que cada cliente web tenga su scope de módulo y permite scopes
  adicionales en el contrato.

## 3. Propuestas (pendientes de DEV2)

### Opción A — Alinear el contrato con el runtime y la guía

Mantener `g2-web` limitado a `deportiva.api`:

1. Quitar `identity.api` de `x-oauth-clients[g2-web].scopes` en `openapi.v2.yaml`.
2. Ajustar el texto genérico de `scope` de `/connect/authorize` para indicar que
   cada cliente solo puede pedir su API o los scopes de identidad que tenga
   explícitamente registrados.
3. Añadir una prueba de rechazo de `g2-web` + `identity.api`.
4. No hay cambio en configuración ni en el guide OAuth.

**Riesgo**: si G2 necesita `/me` o delegación con su propio cliente, deberá
usar otro cliente o un flujo acordado; el contrato 2.0.0 dejaría de prometerlo.

### Opción B — Alinear el runtime con el contrato y la especificación

Permitir que `g2-web` solicite `identity.api` como flujo separado:

1. Añadir `identity.api` a `WebClientScopes[g2-web]` en `IntegrationClients.cs`.
2. Añadir `identity.api` a `WebClients[g2-web].Scopes` en
   `appsettings.Development.json` e `integrationclients.testing.json`.
3. Actualizar `docs/g1/integracion-oauth-intergrupal.md` (tabla y regla
   «g2-web no puede solicitar identity.api»).
4. Añadir una prueba de emisión `g2-web` + `identity.api` con audiencia
   `identity-api`, y otra que siga rechazando dos scopes de recurso en el mismo
   token.
5. No cambiar el contrato 2.0.0: ya lo declara.

**Riesgo/beneficio**: mantiene la promesa contractual y permite a G2 llamar a
`/me`/delegación; requiere confirmación de DEV2 y del acuerdo intergrupal
sobre el alcance de `g2-web`.

## 4. Recomendación DEV1

Se recomienda **Opción B** si G2 necesita endpoints de identidad con su propio
cliente, porque evita modificar el contrato ya propuesto y alinea runtime con
`spec.md`/OpenAPI. Si G2 no debe usar `identity.api`, debe aplicarse la
**Opción A** y reflejarlo también en la especificación. En ambos casos la
decisión corresponde a DEV2; este documento no modifica contratos ni
configuración.
