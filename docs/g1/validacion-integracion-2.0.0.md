# Candidato integrado G1 2.0.0 — validación DEV1

- **Fecha**: 2026-12-12
- **Rama**: `dev1/integracion-g1-2.0.0`
- **Base común**: `6c431d9` (PR #35, #36, #37 y #38 integradas)
- **SDK**: `10.0.405` · **runtime**: `10.0.16`
- **Estado**: candidato técnico para DEV2, DEV4 y DEV5. **Sin PR contra la común** y sin fusionar PR17/PR30.

> **Documento histórico (candidato `5a03e95`, 2026-12-12).** El candidato vigente es `dev1/integracion-g1-2.0.0-final-evidence@693551d`. Su validación está en [`validacion-integracion-final.md`](./validacion-integracion-final.md), con T083 **34/34** (cookie de sesión dedicada A35). Este documento conserva la evidencia y las desviaciones de la integración anterior; no debe usarse como estado actual.

## Composición

| Origen | SHA | Contenido |
| --- | --- | --- |
| Común | `6c431d9` | PR35 NuGet, PR36 T078, PR37 runtime, PR38 cierre T078 |
| DEV2 | `0ea1569` | OAuth/OIDC, audiencias, sesiones y permisos directos |
| DEV1 | `29eca19` | `ConfigureIdentityHost`, `UseMiddlewaresAsync`, inicialización única y G1.Smart |
| DEV5 | `a5c9a3f` | Contrato 2.0.0, clientes intergrupales y corrección del fixture E2E |

Merges de integración:

- `4fd5993`: composición DEV1 + OAuth/OIDC DEV2 sobre la común.
- `11202ac`: PR30 de DEV5 sobre la integración.
- `4167f1a`: salvaguarda del fixture aislado para evitar el 500 del token sintético.

El único conflicto fue `tests/G1.Identity.E2E/SelectorHostFixture.cs`. Se conservaron:

- `ConfigureIdentityHost` y `UseMiddlewaresAsync`.
- Inicialización única (sin seeds ni persistencia duplicados).
- Compatibilidad con clientes intergrupales.
- Solución de DEV5: `ReferenceId`, `UsesAuthorizeStub`, `RequestUriReferencesRequestTokenAsync` y espera por petición (`WaitForRequestAsync`).
- Aserciones originales de `ModuleClientSelectorSpecs` y `TokenStorageSpecs`.

### Fixture y 500

La solución de DEV5 hace pasar las pruebas en Chromium y Firefox, pero la comprobación explícita del estado HTTP mostró que el host aislado seguía recibiendo **500** en la navegación del selector: el request token sintético no tiene payload y OpenIddict lo rechaza.

Se añadió una salvaguarda **solo del fixture** que completa la navegación de `/connect/authorize` antes de `UseAuthentication`, sin emular OAuth y sin tocar las aserciones de DEV5. Verificación instrumentada:

- Chromium: `200` para `g2-web`, `g3-web`, `g4-web` y `selector-browser-tests`.
- Firefox: `200` para los mismos cuatro casos.
- **Ningún 500** en la navegación del selector.

La rama `dev1/integracion-pr30-firefox-diagnostico@047d4c8` se conserva como referencia histórica; no se ha fusionado en bloque.

## Validación ejecutada

| Comprobación | Resultado |
| --- | --- |
| Restore | Correcto |
| Build Release | **0 avisos / 0 errores** |
| ContractTests | **395 total, 394 correctas, 1 omitida, 0 fallos** |
| CompatibilityTests | **8/8** |
| G1.Smart (`SmartAuthenticationTests`) | **6/6** |
| OAuth/OIDC (PKCE, refresh, audiencia, validación, logout, credenciales) | **64/64** |
| E2E Chromium | **28 total, 19 correctas, 9 omitidas, 0 fallos** |
| E2E Firefox (3 ejecuciones) | **28 total, 19 correctas, 9 omitidas, 0 fallos** |
| Selector intergrupal + TokenStorage (foco) | **5/5** en Chromium y Firefox |
| Export OpenAPI (`export-openapi.sh check`) | OK |
| Redocly v1 y v2 | Válidos; 5 avisos preexistentes en cada uno |
| oasdiff v1→v2 | **4/4** cambios conocidos por regla y operación |
| Auditoría NuGet | Sin paquetes vulnerables |
| `git diff --check` | OK |

### Pruebas omitidas (9)

- 6 de `AuthorizationFlowSpecs`: requieren un proveedor OAuth externo y un callback en `https://localhost:3000`. No forman parte del E2E aislado por defecto.
- 3 de `AccessibilitySpecs.HostedSelectorErrorDocumentIsAccessible`: requieren `G1_RUN_SELECTOR_ERROR_A11Y=1`.

Se intentó ejecutar `AuthorizationFlowSpecs` contra el host real con callback local. El intento no se declara superado: el host aplica límites de 5 autorizaciones y 10 resúmenes por minuto, y el logout REST exige antiforgery. Son pruebas de un entorno externo, no del E2E aislado del selector. La cobertura OAuth/OIDC se obtiene de los 64/64 ContractTests.

## T083

Matriz de **29 comprobaciones HTTP** con tokens reales sobre el host integrado: **21/29**. Detalle y desviaciones en [`validacion-t083-integrada.md`](./validacion-t083-integrada.md).

Desviaciones confirmadas:

- `/me` no exige `identity-api`: tres audiencias de módulo devuelven `200` en lugar de `401`.
- `/me` con `g3-service` y `g4-service`: `401` en lugar de `403`.
- Verificación, contactos y delegaciones con audiencia incorrecta: `403` en lugar de `401`.

No se modifican políticas ni endpoints de DEV4. **T083 sigue abierta.**

## Pendiente

- Revisión de DEV2, DEV4 y DEV5 sobre este candidato.
- T083 y las desviaciones de autorización.
- T064, T065 y T093 siguen abiertas.
- PR17 y PR30 siguen en Draft; no se fusionan.
- Azure: login real, claves persistentes, Data Protection y forwarded headers.
- No se declara conformidad 2.0.0 completa.
