# Implementación de la fase A: decisiones y desviaciones del plan

Registro de lo que se implementó de forma distinta a [`plan.md`](../../specs/001-g1-identidad-contrato-mock/plan.md) y [`tasks.md`](../../specs/001-g1-identidad-contrato-mock/tasks.md), para revisión del equipo G1.

## Acuerdo de integración G1–G4 v1.1

El 2 de diciembre de 2026 se cerraron los acuerdos G1–G4. El contrato 2.0.0, el mock y los paquetes los aplican. El acuerdo cambia decisiones que la especificación daba por cerradas, que hay que actualizar en [`spec.md`](../../specs/001-g1-identidad-contrato-mock/spec.md):

| Especificación | Acuerdo G1 v1.1 |
| --- | --- |
| Prohibido `client_credentials` | Client Credentials para `g3-service` y `g4-service`. |
| Refresh token rotativo y `offline_access` | Sin refresh tokens ni `offline_access` en la v1. |
| Audiencias provisionales `g2-api`, `g3-api`, `g4-api` (D-016) | `deportiva-api`, `socios-api`, `g4-api`; una por token. |
| Permisos derivados de los roles | Permisos explícitos; no se deducen de los roles. |
| G1 no expone contactos de terceros; G4 los obtiene de G3 (D-017) | G1 es fuente de contactos verificados y consentimiento; `POST /contacts/lookup` para G4. |
| La relación tutor-menor la gestiona G3 | La gestiona G1; `GET /me/delegations/{subjectUserId}`. |
| Códigos `identity.*` | Códigos `UNAUTHENTICATED`, `FORBIDDEN`, `USER_NOT_FOUND`, etc. |
| Clientes `cli_*` en puertos 5173–5176 | `g2-web`, `g3-web`, `g4-web` en `https://localhost:5173`. |

## Desviaciones respecto al plan

| Plan | Implementado | Motivo |
| --- | --- | --- |
| Mock con OpenIddict 7.8.0 y EF Core InMemory | Mock ligero en Minimal APIs: estado en memoria y emisión propia de JWT RS256 con `Microsoft.IdentityModel.JsonWebTokens` | Mock más simple de construir y de usar, con el mismo comportamiento observable. La fase B sigue prevista con Identity y OpenIddict (ADR-0001). |
| EF Core InMemory (ADR-0002) | Colecciones en memoria | Sin EF no hay esquema ni migraciones en el mock. |
| Sin biblioteca compartida | Paquete NuGet `G1.Identity.Client` | DTOs, validación JWT y tokens de servicio comunes para G2, G3 y G4. El acuerdo dice que cada consumidor mantiene su transporte: el cliente HTTP del paquete es opcional. |
| Selector de personas en React | Página HTML accesible servida por el mock en `/mock/login` | El selector debe vivir en el origen del emisor para fijar su cookie de sesión. |
| Documento en `/openapi/v1.json` | YAML normativo servido en `/openapi/v1.yaml` | Una sola fuente de verdad; la prueba `Contract_DocumentsExactlyTheMappedRoutes` detecta rutas no documentadas. |
| 18 personas | 22 personas | Las 19 de la spec más los casos del acuerdo: delegación parcial, sin consentimiento y tutor sin delegación. |

## Pendiente

- Actualizar `spec.md`, `plan.md` y `tasks.md` con el acuerdo (tabla anterior).
- Decidir cómo obtiene el backend de G2 o G3 el token de `identity-api` del tutor para consultar la delegación.
- Pruebas E2E con Playwright y accesibilidad con axe-core (T053, T054).
- CI con `oasdiff`, lint del contrato y escaneo de secretos (T006, T056).
- Publicación de los paquetes en GitHub Packages privado con versiones inmutables, como pide el acuerdo.
