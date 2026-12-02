# Implementación de la fase A: decisiones y desviaciones del plan

Registro de lo que se implementó de forma distinta a [`plan.md`](../../specs/001-g1-identidad-contrato-mock/plan.md) y [`tasks.md`](../../specs/001-g1-identidad-contrato-mock/tasks.md), para revisión del equipo G1.

## Desviaciones

| Plan | Implementado | Motivo |
| --- | --- | --- |
| Mock con OpenIddict 7.8.0 y EF Core InMemory | Mock ligero en Minimal APIs: estado en memoria del proceso y emisión propia de JWT RS256 con `Microsoft.IdentityModel.JsonWebTokens` | Decisión del equipo: un mock más simple de construir y de usar. Mantiene el mismo flujo observable (Authorization Code + PKCE S256, refresh rotativo, JWKS, revocación y logout). La fase B sigue prevista con Identity y OpenIddict (ADR-0001). |
| EF Core InMemory (ADR-0002) | Colecciones en memoria, sin base de datos | Sin EF no hay esquema ni migraciones, así que la restricción técnica 4 no aplica al mock. ADR-0002 sigue pendiente para la fase B. |
| Sin biblioteca compartida de DTOs | Paquete NuGet `G1.Identity.Client` | Petición del equipo: DTOs, cliente tipado y validación JWT comunes para G2, G3 y G4. Los consumidores pueden seguir generando clientes desde el contrato. El mock usa los mismos DTOs, lo que evita que diverjan. |
| Selector de personas en React (`G1.Identity.Mock.Ui`) | Página HTML accesible servida por el mock en `/mock/login` | El selector debe vivir en el origen del emisor para fijar su cookie de sesión. El frontend React de G1 es el portal y la librería `@g1/auth-react`. |
| Documento generado en runtime en `/openapi/v1.json` | El YAML normativo se sirve tal cual en `/openapi/v1.yaml` | Una sola fuente de verdad. La prueba `Contract_DocumentsExactlyTheMappedRoutes` detecta rutas no documentadas. |
| Antiforgery de ASP.NET en escrituras con cookie | Cabecera obligatoria `X-G1-CSRF` en escrituras con cookie | Defensa por cabecera personalizada con CORS restringido a los clientes registrados; documentada en el contrato 1.1.0. |
| 18 personas | 19 personas | La tabla normativa de la spec (5.5) lista 19 claves. |

## Pendiente de la fase A

- Pruebas E2E con Playwright y accesibilidad con axe-core (T053, T054).
- CI con `oasdiff`, lint del contrato y escaneo de secretos (T006, T056).
- Prueba de compatibilidad con SQLite (T055): ya no aplica sin EF Core.
- Ratificar el catálogo provisional de roles y permisos (D-002) y las audiencias (D-016).
