# Clasificación de tareas pendientes — cierre G1 Identity 2.0.0

- **Fecha**: 2026-12-20
- **Base de revisión**: `specs/001-g1-identidad-contrato-mock/tasks.md` actualizado el 2026-12-20.
- **Regla**: se distingue la finalización técnica con evidencia del cierre formal que requiera aceptación, revisión o merge; no se declara cerrado lo que no haya ocurrido.
- **Actualización post-merge (2026-12-20)**: PR #41 fusionada en `cdd7250c61674171e673997872b2609ec02ac40a`; DEV4 aprobó formalmente `440c70c` y cerró T088, T089 y T090/D-022 conjuntamente con DEV2. T083 queda cerrada por aceptación formal expresa de DEV2 sobre el HEAD `440c70c` con evidencia de 34/34 comprobaciones correctas. T064, T065 y T093 quedan cerradas tras fusión y CI verde. Permanecen abiertas T052 y T056.

## A. Completadas con evidencia y conformidad técnica (listas para cierre formal)

`T004`, `T018`, `T029`, `T033`, `T035`, `T036`, `T037`, `T038`, `T040`, `T041`, `T042`, `T044`, `T045`, `T053`, `T054`, `T058`, `T061`, `T063`, `T066`, `T068`, `T069`, `T070`, `T071`, `T072`, `T083`, `T084`, `T085`, `T086`, `T087`, `T088`, `T089`, `T091`.

Evidencia principal:

- `T004`/`T029`: UI React/TypeScript y selector; build y E2E Chromium/Firefox.
- `T018`, `T033`, `T035`, `T038`, `T040`, `T041`, `T042`, `T044`, `T045`, `T068`, `T069`, `T088`, `T089`: implementación y suites DEV4/DEV1; `AuthorizationTests` + `AuditTests` dentro de ContractTests 467/466/1 y `SessionTests`/`SessionEndpointTests` verdes; conformidad DEV4 en políticas y auditoría.
- `T036`, `T037`, `T071`, `T084`–`T087`: implementación y pruebas DEV3; conformidad técnica DEV3; T083 34/34.
- `T083`: aceptación formal expresa de DEV2 sobre el HEAD `440c70c` con matriz **34/34** ([evidencia](./evidencias/t083-34-34.txt)); cerrada el 2026-12-20.
- `T053`, `T054`, `T058`, `T061`, `T063`, `T070`, `T072`, `T091`: implementación/evidencia DEV5; `AuthorizationFlowSpecs` 6/6, automatización 7/7 por navegador, T061 1/1 (p95 1.650 ms) y T054 NVDA consolidada en [`evidencias/t054-nvda.md`](./evidencias/t054-nvda.md).
- `T066`: `SecurityHeadersAndSecretScanTests` y `PipelineIntegrationTests`.

## A.1 Tareas DEV1 técnicamente completadas el 2026-12-20 (cierre formal pendiente de PR)

- `T064`: revisión final con `code-review`; hallazgo IMPORTANT de reconstrucción Release en `export-openapi.sh` corregido y riesgos residuales documentados.
- `T065`: quickstart completo desde clon limpio; SC-001 **42 s** (≤15 min) y trazabilidad SC-001 a SC-018 en `docs/g1/validacion-fase-a.md`; incidencias de reproducibilidad corregidas.
- `T093`: runtime publica OpenAPI 2.0.0 en `/openapi/v1.json` (21 rutas/23 operaciones verificadas por HTTP), `openapi.v1.yaml` histórico preservado, Redocly/oasdiff/seguridad/exportación en verde, PR #41 fusionada en `cdd7250` con CI remota verde.

Evidencia conjunta: [`cierre-dev1-t093-t064-t065.md`](./cierre-dev1-t093-t064-t065.md). El cierre formal queda sujeto a CI remota final, revisión y aprobación de la PR.

## B. Pendientes de regresión posterior a la fusión

- `T039`, `T046`, `T051`: validaciones de US3/US4/US5 con `quickstart.md`; repetir sobre la común tras la fusión y registrar resultados.
- `T057`: validación completa de US6; depende de la regresión posterior a la fusión y de T052/T054/T056.
- `T092`: aceptación de US6/US7 y E2E posteriores a la fusión; incluye el cierre de T054/T057/US6.

## C. Pendientes de aceptación funcional

- `T034`: la casuística de tokens inválidos está cubierta en `EdgeCaseTokenTests`/`TokenValidationTests`, pero falta la aceptación formal del alcance literal de la tarea.
- `T052`: alcance actualizado a las 23 operaciones de `openapi.v2.yaml`; las 19 operaciones de v1 permanecen como histórico y se comprueba su correspondencia por método/ruta. Sigue abierta hasta que las respuestas HTTP de éxito/error de cada operación se validen contra el esquema en la matriz `tests/G1.Identity.ContractTests/README.md`; evidencia actual en `docs/g1/validacion-dev2-t052-userinfo.md`.
- `T060`: revisión formal de cabeceras/CORS/antiforgery/rate limit/CSP/logs por DEV4.
- `T062`: revisión lingüística castellano/inglés y textos `.resx`/UI por DEV5.
- `T088`, `T089`, `T090`: cerradas formalmente por revisión APPROVED de DEV4 sobre `440c70c`; T090/D-022 conjuntamente con la conformidad de DEV2 registrada.

## D. Bloqueadas por dependencias externas

- `T056`: pasos de CI integrados y CI de rama/PR verde; comprobado el 2026-12-20 que `main` tiene el workflow activo y 13 ejecuciones programadas exitosas sobre `main@dac8e40` (última `50604343338`), pero no hay ejecución programada de esta rama/PR #41 y no se modifica `main` ni se fusiona. **Permanece abierta** y no se declara superada una ejecución programada de esta integración que no haya ocurrido.

## Notas de cierre

- `T054` cuenta con evidencia DEV5 y consolidación propia; su marcado en `tasks.md` queda para DEV5/equipo.
- `T083` cerrada por aceptación formal expresa de DEV2 sobre el HEAD `440c70c` con evidencia de 34/34 comprobaciones correctas.
- `T064`, `T065` y `T093` quedan cerradas tras la fusión de PR #41 (`cdd7250`) y CI remota verde.
- `T056` permanece abierta con el estado real documentado.
- El runtime 2.0.0 está publicado técnicamente; no se declara por ello el cierre administrativo de todas las decisiones o tareas externas.
