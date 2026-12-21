# T056 — evidencia de CI programada

**Estado a 2026-12-21: implementada sin evidencia programada de la integración.**
Seguimiento técnico: DEV5, por delegación de DEV1. T056 sigue abierta; SC-005
tiene validación local controlada y ejecución Chromium en CI, pero la
ejecución programada de `main` no incluye esta integración. Criterios: [T056](../../../specs/001-g1-identidad-contrato-mock/tasks.md),
[SC-005, SC-006 y SC-009](../../../specs/001-g1-identidad-contrato-mock/spec.md).

La [PR #41](https://github.com/adrianpascualdev/DCU/pull/41), HEAD
`440c70cf49c1cb3a4a2c56f99c0125d51b222f9c`, se fusionó en
`001-g1-identidad-contrato-mock` como `cdd7250c61674171e673997872b2609ec02ac40a`.
La [PR #42](https://github.com/adrianpascualdev/DCU/pull/42), revisada y
fusionada el 2026-12-21 como
`b0f663ecee1100baa4a022a135521078cec5f6dc`, incorpora el arnés
`scripts/test-oauth-e2e.ps1` a la CI de push/PR (Chromium) y mantiene Firefox
en el job programado. La rama común contiene ambas fusiones; `main` sigue en
`dac8e40c32b6fc911cd527c85f20b06ba0ccf63f` y no las contiene. La CI de push
posterior a la fusión de PR #42
([`50761033359`](https://github.com/adrianpascualdev/DCU/actions/runs/50761033359))
terminó `success`. Los 13 runs `schedule` consultados se ejecutaron sobre ese
mismo SHA anterior de `main`; el último,
[50604343338](https://github.com/adrianpascualdev/DCU/actions/runs/50604343338)
del 2026-12-20 a las 08:54:10 UTC, ejecutó Firefox con éxito, pero no
incluye esta integración ni el arnés OAuth. No cuenta para el cierre.

El [workflow](../../../.github/workflows/ci-g1-identity.yml) usa
`0 3 * * *` (UTC); el job Firefox admite `schedule` y `workflow_dispatch`.
Para T056 se requiere un run con `event=schedule`: el disparo manual no lo
sustituye. El arnés de la propuesta exige seis escenarios OAuth correctos
por navegador y falla si alguno queda omitido. En el worktree local sobre
`440c70c` dio **6 correctas, 0 fallidas y 0 omitidas** tanto en Chromium como
en Firefox. La suite general con errores de accesibilidad habilitados dio
**22 correctas, 0 fallidas y 6 omitidas** por navegador; esas seis omisiones
son precisamente los escenarios que ejecuta el arnés por separado. Estas
cifras no proceden de GitHub Actions.

## Condición para el cierre

DEV1 y el equipo deben autorizar e integrar en `main` la línea común y el
workflow revisado con su arnés. Después, DEV5 debe comprobar el primer run
programado que incluya ambos cambios, verificar resultados y someter esta
evidencia y el cierre de T056 a aceptación del equipo. No se requiere
cambiar el cron para acreditar el cierre.

## Comprobación reproducible

Desde un clon con las referencias de `main` actualizadas, con `gh` autenticado
para lectura:

```bash
repo=adrianpascualdev/DCU
gh api "repos/$repo" --jq .default_branch
gh pr view 41 -R "$repo" --json state,headRefOid,baseRefName,mergeCommit
gh run list -R "$repo" --workflow ci-g1-identity.yml --branch main \
  --event schedule --limit 20 \
  --json databaseId,url,event,headBranch,headSha,createdAt,status,conclusion

# Sustituye por el ID programado candidato y el SHA publicado con la corrección CI.
run_id='ID_PROGRAMADO'
workflow_sha='SHA_PUBLICADO_DEL_WORKFLOW'
firefox_job_id='ID_JOB_FIREFOX'
run_sha=$(gh run view "$run_id" -R "$repo" --json headSha --jq .headSha)
git merge-base --is-ancestor cdd7250c61674171e673997872b2609ec02ac40a "$run_sha"
git merge-base --is-ancestor "$workflow_sha" "$run_sha"
gh run view "$run_id" -R "$repo" --json event,headBranch,headSha,createdAt,url,conclusion,jobs
gh run view "$run_id" -R "$repo" --job "$firefox_job_id" --log
```

Los dos controles de ancestros deben devolver 0. Comprueba en el run de
`main` que el job Firefox y su paso OAuth terminaron con `success`, que se
ejecutaron los seis casos sin omisiones y que los pasos de Redocly, oasdiff y
escaneo de secretos pasaron. Comprueba también un run `pull_request` con
Chromium y los seis escenarios ejecutados para acreditar el resto de SC-005.
Si el run correcto no permite acceder al recuento en logs, resumen o
artefactos, registra la evidencia como no verificable.

## Registro del run válido — pendiente

La validación local controlada del 2026-12-21 repitió los seis escenarios en
Chromium y Firefox: **6 correctas, 0 fallidas y 0 omitidas por navegador**.
No es un run `schedule` de GitHub Actions y no cierra T056. La CI de push/PR
ejecuta Chromium con el arnés OAuth; falta el primer run programado en `main`
que contenga la integración común.

| Dato | Evidencia |
| --- | --- |
| Run ID, URL y fecha UTC | Pendiente (`event=schedule`, `main`) |
| Evento, rama y SHA | Pendiente (`schedule`, `main`) |
| SHA de integración y del workflow comprobados como ancestros | Pendiente |
| Job Firefox, conclusión y enlace | Pendiente |
| Firefox general: correctas / fallidas / omitidas y motivo | Pendiente |
| Firefox OAuth: correctas / fallidas / omitidas | Pendiente (criterio `6 / 0 / 0`) |
| PR/Chromium OAuth: run, SHA y recuento | Pendiente del run de la rama publicada (criterio `6 / 0 / 0`); la CI de push post-merge de PR #42 `50761033359` pasó en `b0f663e` |
| Redocly, oasdiff y escaneo de secretos | Pendiente |
| Logs, resumen o artefactos, sin copiar credenciales | Pendiente |
| Aceptación del equipo / cierre formal | Pendiente |
