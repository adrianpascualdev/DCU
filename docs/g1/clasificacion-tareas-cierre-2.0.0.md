# Clasificación final de tareas — cierre G1 Identity 2.0.0

- **Fecha**: 2026-12-21
- **Base**: `dev1/cierre-final-g1-2.0.0` sobre la común
  `b0f663ecee1100baa4a022a135521078cec5f6dc` (PR #42 fusionada).
- **`main`**: sin cambios en `dac8e40c32b6fc911cd527c85f20b06ba0ccf63f`.
- **Evidencia**: [`cierre-final-g1-2.0.0.md`](./cierre-final-g1-2.0.0.md).
- **Regla**: cierre basado en evidencia ejecutada y criterios objetivos; no se
  atribuyen aprobaciones externas no recibidas.

## Resultado

- **92/93 tareas cerradas** en
  `specs/001-g1-identidad-contrato-mock/tasks.md`.
- **1 tarea abierta**: **T056**, bloqueada por la ausencia de una ejecución
  programada (`event=schedule`) en `main` que incluya la integración. Las 13
  ejecuciones programadas existentes corresponden a `main@dac8e40` y no
  contienen estos cambios; no se modifica `main`.

## Tareas cerradas en esta revisión final (38)

- **DEV3**: T036, T037, T051, T071, T084, T085, T086, T087.
- **DEV4**: T018, T033, T034, T035, T038, T039, T040, T041, T042, T044,
  T045, T046, T052, T060, T066, T068, T069.
- **DEV5**: T004, T029, T053, T054, T057, T058, T061, T062, T063, T070,
  T072, T091, T092.

Ya estaban cerradas T064, T065, T083, T088, T089, T090 y T093, además de
las tareas de fases anteriores (DEV1 28/29, DEV2 14/14, DEV3 17/17,
DEV4 20/20, DEV5 13/13; único pendiente global: T056).

## Evidencia transversal

- Build Release `G1.Identity.slnx`: 0 avisos / 0 errores.
- UI React/TypeScript/Vite: `npm ci`, typecheck y build correctos.
- `G1.Identity.ContractTests`: 480 total, 479 correctas, 1 omitida
  (T061 sin host), 0 fallidas.
- `G1.Identity.CompatibilityTests`: 8/8.
- E2E Chromium y Firefox: 28 total, 22 correctas, 6 omitidas OAuth, 0
  fallidas por navegador; `AccessibilitySpecs` 7/7 por navegador.
- OAuth controlado en Chromium y Firefox: 6/6 por navegador.
- T061: 1/1 con p95 3.652 ms (100 muestras, 5 calentamientos).
- Quickstart controlado §§5, 7, 8, 9 y 17: OK.
- Redocly v1/v2 sin errores; oasdiff 6/6 diferencias conocidas;
  `export-openapi.sh all` OK; NuGet y escaneo de secretos limpios.

## T056 — bloqueo externo

- Workflow y pasos de OAuth/Redocly/oasdiff/escaneo integrados; CI de push/PR
  verde (incluido run `50761033359` posterior a PR #42 en `b0f663e`).
- No existe run `event=schedule` en `main` que contenga la integración; no se
  declara superada una ejecución programada que no ha ocurrido.
- Detalle en [`evidencias/t056-ci-programada.md`](./evidencias/t056-ci-programada.md).
