# Validación T083 sobre el host integrado — matriz HTTP

- **Fecha**: 2026-12-12 (histórico; actualizado 2026-12-14)
- **Rama**: `dev1/integracion-g1-2.0.0` (histórico); vigente `dev1/integracion-g1-2.0.0-final-evidence`
- **Host**: `src/G1.Identity.Mock` en `Development`, `https://localhost:7180`
- **Runtime**: SDK `10.0.405`, `Microsoft.NETCore.App` / `Microsoft.AspNetCore.App` `10.0.16`
- **Tokens**: reales, emitidos por el propio host
  - Authorization Code + PKCE S256 para `g2-web`, `g3-web` y `g4-web`.
  - Client Credentials para `g3-service` y `g4-service`.
- **Alcance**: 29 comprobaciones HTTP. No se modifican políticas ni endpoints de DEV4. T083 sigue abierta.

> **Actualización 2026-12-14 — diseño C.** La validación de este documento es **histórica** (candidato `5a03e95`, 21/29). La matriz vigente es **34/34**: conserva los 33 casos y añade el caso obligatorio A35 de cookie de sesión dedicada. Se conserva en [`evidencias/t083-34-34.txt`](./evidencias/t083-34-34.txt) y se ejecuta con [`scripts/validate-t083.sh`](../../scripts/validate-t083.sh) sobre `dev1/integracion-g1-2.0.0-final-evidence`, con tokens reales y sin modificar políticas.

## Matriz vigente 2026-12-14 — 34/34

| Grupo | Casos | Correctos | Evidencia |
| --- | ---: | ---: | --- |
| `/me` | 15 | 15 | Incluye anónimo, Bearer inválido, audiencias de módulo, tokens de servicio, `identity-api`, ID token, Bearer con cookie y cookie de sesión dedicada (A35). |
| Verificación G3 | 8 | 8 | Incluye audiencia incorrecta (`401`) y permiso insuficiente (`403`). |
| Contactos G4 | 6 | 6 | Incluye audiencia incorrecta (`401`) y cliente no autorizado (`403`). |
| Delegaciones G2/G3 | 5 | 5 | Servicio (`403`), usuario con audiencia incorrecta (`401`) y tutor con delegación (`200`). |
| **Total** | **34** | **34** | [`evidencias/t083-34-34.txt`](./evidencias/t083-34-34.txt) |

Correcciones confirmadas frente a la validación histórica:

- `/me` con audiencia de módulo → `401` (antes `200`).
- `/me` con `g3-service`/`g4-service` y `identity-api` → `403` (antes `401`).
- Verificación/contactos con audiencia incorrecta → `401` (antes `403`).
- Delegación con token de servicio → `403` (identidad de servicio, no tutor); delegación con token de usuario y audiencia incorrecta → `401`.

**Diferencia entre la matriz reproducible y la suite del repositorio:** la matriz HTTP de 34 casos con tokens reales no es el recuento de la suite. En el repositorio:

- `AuthorizationTests` + `AuditTests`: **32/32**.
- `G1.Identity.ContractTests`: **423 total, 422 correctos, 1 omitido, 0 fallos**.

**Cookie-only `/me`:** el diseño C añade la cookie dedicada `__Host-g1.api-session`. El caso A35 exige `200` y `sid`; el diseño y las decisiones pendientes están en [`analisis-me-cookie-sid.md`](./analisis-me-cookie-sid.md).

## Resultado histórico 2026-12-12

**21/29 coinciden con el contrato. 8 desviaciones.**

| Grupo | Comprobaciones | Correctas |
| --- | ---: | ---: |
| `/me` | 12 | 7 |
| Verificación G3 | 8 | 6 |
| Contactos G4 | 6 | 4 |
| Delegaciones G2/G3 | 3 | 2 |
| **Total** | **29** | **21** |

## Matriz completa

| # | Comprobación | Observado | Esperado | Resultado |
| --- | --- | ---: | ---: | --- |
| A01 | `/me` anónimo | 401 | 401 | OK |
| A02 | `/me` Bearer inválido | 401 | 401 | OK |
| A03 | `/me` `g2-web` `aud=deportiva-api` | 200 | 401 | **Desviación** |
| A04 | `/me` `g3-web` `aud=socios-api` | 200 | 401 | **Desviación** |
| A05 | `/me` `g4-web` `aud=g4-api` | 200 | 401 | **Desviación** |
| A06 | `/me` `g4-service` `aud=deportiva-api` | 401 | 401 | OK |
| A07 | `/me` `g4-service` `aud=socios-api` | 401 | 401 | OK |
| A08 | `/me` `g3-service` `aud=identity-api` | 401 | 403 | **Desviación** |
| A09 | `/me` `g4-service` `aud=identity-api` | 401 | 403 | **Desviación** |
| A10 | `/me` `g3-web` `aud=identity-api` | 200 | 200 | OK |
| A11 | `/me` `g4-web` `aud=identity-api` | 200 | 200 | OK |
| A12 | `/me` con ID token como Bearer | 401 | 401 | OK |
| B13 | Verificación anónima | 401 | 401 | OK |
| B14 | Verificación con Bearer inválido | 401 | 401 | OK |
| B15 | Verificación con `g3-service` válido | 200 | 200 | OK |
| B16 | Verificación de identidad inactiva | 200 | 200 | OK |
| B17 | Verificación de identidad inexistente | 404 | 404 | OK |
| B18 | Verificación con `g4-service` `aud=deportiva-api` | 403 | 401 | **Desviación** |
| B19 | Verificación con `g4-service` `aud=identity-api` | 403 | 403 | OK |
| B20 | Verificación con `g3-web` `aud=identity-api` | 403 | 403 | OK |
| C21 | Contactos anónimo | 401 | 401 | OK |
| C22 | Contactos con Bearer inválido | 401 | 401 | OK |
| C23 | Contactos con `g4-service` válido | 200 | 200 | OK |
| C24 | Contactos con `g4-service` `aud=deportiva-api` | 403 | 401 | **Desviación** |
| C25 | Contactos con `g3-service` | 403 | 403 | OK |
| C26 | Contactos con `g4-web` | 403 | 403 | OK |
| D27 | Delegaciones anónimo | 401 | 401 | OK |
| D28 | Delegaciones con `g4-service` `aud=deportiva-api` | 403 | 401 | **Desviación** |
| D29 | Delegaciones con `g3-service` | 403 | 403 | OK |

## Desviaciones y responsabilidad

1. **`/me` no exige `identity-api`** (A03–A05). Un token válido de `g2-web`, `g3-web` o `g4-web` con audiencia de módulo devuelve `200`; el contrato exige `401` porque el token no es válido para `identity-api`. Corresponde a DEV4: política de audiencia de `/me`.
2. **`/me` con token de servicio** (A08–A09). `g3-service` y `g4-service` con `identity-api` devuelven `401 identity.session.invalid`; el contrato exige `403`. La autenticación es correcta: el endpoint rechaza por ausencia de sesión de persona. Corresponde a DEV4/DEV3: distinción entre identidad de servicio y sesión humana.
3. **Verificación con audiencia incorrecta** (B18). `g4-service` con `deportiva-api` devuelve `403`; el contrato exige `401`. La denegación es correcta, pero el estado no distingue audiencia inválida de permiso insuficiente.
4. **Contactos con audiencia incorrecta** (C24). Mismo caso que B18 sobre `/contacts/lookup`.
5. **Delegaciones con audiencia incorrecta** (D28). Mismo patrón sobre `/me/delegations/{subjectUserId}`; no estaba listado entre las cuatro desviaciones conocidas, pero es análogo.

Los cuatro casos conocidos se confirman: verificación y contactos con audiencia incorrecta (`403`→`401`), `/me` con `g3-service` (`401`→`403`) y ausencia del requisito `identity-api` en `/me`. Se añaden `g4-service` en `/me` y la delegación con audiencia incorrecta.

No se ha modificado ninguna política, filtro ni endpoint para forzar estos resultados. T083 no se cierra.
