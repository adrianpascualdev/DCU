# Evidencias T083

- `t054-nvda.md`: consolidación de la evidencia T054/SC-008/NFR-005 aportada por DEV5 (automatización 7/7 por navegador y revisión manual NVDA del 2026-12-15).
- `t083-34-34.txt`: salida completa de la matriz HTTP vigente (34/34) de la rama local `dev1/integracion-g1-2.0.0-definitiva`, con los 33 casos originales y el caso obligatorio A35 de cookie de sesión dedicada.
- `t083-33-33.txt`: evidencia histórica del candidato anterior (33/33 y cookie-only `/me` en 401). Se conserva para trazabilidad; no es el estado vigente.
- Script: [`../../../scripts/validate-t083.sh`](../../../scripts/validate-t083.sh), que compila y arranca el host, ejecuta [`../../../scripts/t083-matrix.py`](../../../scripts/t083-matrix.py) y lo detiene.
- Requisitos: SDK/runtime .NET 10, `curl`, `python3` y secretos locales de `g3-service`/`g4-service` en `G1_T083_G3_SECRET`/`G1_T083_G4_SECRET`.
- El host se ejecuta en `Development` sobre `https://localhost:7180` con los clientes intergrupales de `appsettings.Development.json`. No se versionan secretos ni se crean recursos.

```bash
G1_T083_G3_SECRET=... G1_T083_G4_SECRET=... bash scripts/validate-t083.sh
```

La matriz 34/34 es una validación HTTP reproducible con tokens reales. No sustituye la suite del repositorio:

- `AuthorizationTests` + `AuditTests`: **32/32**.
- `G1.Identity.ContractTests`: **467 total, 466 correctos, 1 omitido (T061, ejecutada aparte 1/1, p95 1.650 ms), 0 fallos**.

El caso A35 exige `/me` con la cookie dedicada `__Host-g1.api-session` y un `sid`
válido. El diseño y las decisiones pendientes están en
[`../analisis-me-cookie-sid.md`](../analisis-me-cookie-sid.md).
