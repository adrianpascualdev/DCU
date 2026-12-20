# Clasificación de tareas pendientes — cierre G1 Identity 2.0.0

- **Fecha**: 2026-12-20
- **Base de revisión**: `specs/001-g1-identidad-contrato-mock/tasks.md` sin modificar en esta fase.
- **Regla**: no se marca ninguna tarea como cerrada si falta su evidencia o aceptación real; esta clasificación prepara el cierre para los responsables.

## A. Completadas con evidencia y conformidad técnica (listas para cierre formal)

`T004`, `T018`, `T029`, `T033`, `T035`, `T036`, `T037`, `T038`, `T040`, `T041`, `T042`, `T044`, `T045`, `T053`, `T054`, `T058`, `T061`, `T063`, `T066`, `T068`, `T069`, `T070`, `T071`, `T072`, `T084`, `T085`, `T086`, `T087`, `T088`, `T089`, `T091`.

Evidencia principal:

- `T004`/`T029`: UI React/TypeScript y selector; build y E2E Chromium/Firefox.
- `T018`, `T033`, `T035`, `T038`, `T040`, `T041`, `T042`, `T044`, `T045`, `T068`, `T069`, `T088`, `T089`: implementación y suites DEV4/DEV1; `AuthorizationTests` + `AuditTests` 32/32 y `SessionTests`/`SessionEndpointTests` verdes; conformidad DEV4 en políticas y auditoría.
- `T036`, `T037`, `T071`, `T084`–`T087`: implementación y pruebas DEV3; conformidad técnica DEV3; T083 34/34.
- `T053`, `T054`, `T058`, `T061`, `T063`, `T070`, `T072`, `T091`: implementación/evidencia DEV5; `AuthorizationFlowSpecs` 6/6, automatización 7/7 por navegador, T061 1/1 y T054 NVDA consolidada en [`evidencias/t054-nvda.md`](./evidencias/t054-nvda.md).
- `T066`: `SecurityHeadersAndSecretScanTests` y `PipelineIntegrationTests`.

## B. Pendientes de regresión posterior a la fusión

- `T039`, `T046`, `T051`: validaciones de US3/US4/US5 con `quickstart.md`; repetir sobre la común tras la fusión y registrar resultados.
- `T057`: validación completa de US6; depende de la regresión posterior a la fusión y de T052/T054/T056.
- `T092`: aceptación de US6/US7 y E2E posteriores a la fusión; incluye el cierre de T054/T057/US6.
- `T093`: validación final de PR, CI de la común y merge; la PR se abre pero no se fusiona hasta la conformidad definitiva.

## C. Pendientes de aceptación funcional

- `T034`: la casuística de tokens inválidos está cubierta en `EdgeCaseTokenTests`/`TokenValidationTests`, pero falta la aceptación formal del alcance literal de la tarea.
- `T052`: matriz completa de las 19 operaciones y respuestas de error en `tests/G1.Identity.ContractTests/README.md`; el documento identifica huecos de contrato (p. ej. paginación inválida) que requieren decisión de DEV4/DEV1.
- `T060`: revisión formal de cabeceras/CORS/antiforgery/rate limit/CSP/logs por DEV4.
- `T062`: revisión lingüística castellano/inglés y textos `.resx`/UI por DEV5.
- `T064`: revisión final del diff con `code-review` y cierre/documentación de hallazgos.
- `T065`: recorrido completo de `quickstart.md` y trazabilidad SC-001 a SC-012, incluido el recorrido cronometrado de 15 minutos.
- `T083`: matriz 34/34 y regresión definitiva documentadas; DEV2 debe confirmar la aceptación formal tras revisar `47d3244` y la regresión publicada.
- `T090`: semántica D-022 conforme por DEV2 y prueba 1/1; falta cierre formal conjunto DEV2/DEV4.

## D. Bloqueadas por dependencias externas

- `T056`: los pasos de CI están integrados y la CI de rama es verde; la ejecución programada de Firefox depende de que el workflow esté en la rama por defecto `main`, que no se modifica en esta fase.

## Notas de cierre

- `T054` cuenta con evidencia DEV5 y consolidación propia; su marcado en `tasks.md` queda para DEV5/equipo.
- `T083` y `T090` no se cierran sin aceptación expresa de DEV2/DEV4.
- No se modifica `tasks.md` en esta integración.
- No se declara completado US6/US7 ni el runtime `2.0.0` desplegado.
