# Evidencias T083

- `t083-33-33.txt`: salida completa de la matriz HTTP vigente (33/33) y del caso adicional cookie-only de `/me` (401 conocido).
- Script: [`../../../scripts/validate-t083.sh`](../../../scripts/validate-t083.sh), que compila y arranca el host, ejecuta [`../../../scripts/t083-matrix.py`](../../../scripts/t083-matrix.py) y lo detiene.
- Requisitos: SDK/runtime .NET 10, `curl`, `python3` y secretos locales de `g3-service`/`g4-service` en `G1_T083_G3_SECRET`/`G1_T083_G4_SECRET`.
- El host se ejecuta en `Development` sobre `https://localhost:7180` con los clientes intergrupales de `appsettings.Development.json`. No se versionan secretos ni se crean recursos.

```bash
G1_T083_G3_SECRET=... G1_T083_G4_SECRET=... bash scripts/validate-t083.sh
```

La matriz 33/33 es una validación HTTP reproducible de 33 casos con tokens reales. La validación externa 33/33 coincide en resultado, pero no sustituye la suite del repositorio:

- `AuthorizationTests` + `AuditTests`: **32/32**.
- `G1.Identity.ContractTests`: **410 total, 409 correctos, 1 omitido, 0 fallos**.

El caso cookie-only `/me` no forma parte de los 33 y se analiza en [`../analisis-me-cookie-sid.md`](../analisis-me-cookie-sid.md).
