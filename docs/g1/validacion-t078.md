# Validación de cierre T078 — comparación OpenAPI 1.0.0 → 2.0.0

- **Fecha**: 2026-12-11
- **Rama**: `dev1/t078-oasdiff-v2`
- **PR**: [#36](https://github.com/adrianpascualdev/DCU/pull/36)
- **Fusión**: `5f55ad87afd00378232c9f498ba8c08f61e1bf8e`
- **Alcance**: T078 exclusivamente. No se modifican `openapi.v1.yaml` ni `openapi.v2.yaml`, ni las pruebas de runtime.

## 1. Implementación

`.github/workflows/ci-g1-identity.yml` incorpora:

1. Instalación de **oasdiff 1.43.0** desde el release oficial.
2. Verificación del SHA-256 del artefacto:
   `bbea2c3c731e5f68fca65d459a239cc8cd55b2e9a0b67322c001c0c2d1ffb4c5`.
3. Ejecución de `scripts/check-openapi-2.0.sh`.
4. Sustitución de las acciones móviles `oasdiff/oasdiff-action/breaking@v0`
   por el binario fijado, tanto en la comparación 1.0.0→2.0.0 como en el guard
   del contrato v1.

El paso es informativo para los cuatro cambios intencionados, pero falla si:

- la versión de oasdiff no es la fijada;
- oasdiff termina con error de ejecución;
- falta alguno de los cuatro cambios esperados;
- aparece un cambio inesperado.

No se comprueba únicamente la cantidad de cambios.

## 2. Cambios esperados verificados por regla y operación

| Regla | Operación | operationId | Ruta | Detalle |
| --- | --- | --- | --- | --- |
| `request-parameter-became-enum` | GET | `authorize` | `/connect/authorize` | `client_id` |
| `request-property-enum-value-removed` | POST | `revokeToken` | `/connect/revoke` | `refresh_token` de `token_type_hint` |
| `request-property-enum-value-removed` | POST | `exchangeToken` | `/connect/token` | `refresh_token` de `grant_type` |
| `request-property-removed` | POST | `exchangeToken` | `/connect/token` | propiedad `refresh_token` |

Salida local con oasdiff 1.43.0:

```text
OK: 4 cambios conocidos, identificados por regla y operación:
  - request-parameter-became-enum GET authorize /connect/authorize
  - request-property-enum-value-removed POST revokeToken /connect/revoke
  - request-property-enum-value-removed POST exchangeToken /connect/token
  - request-property-removed POST exchangeToken /connect/token
```

## 3. Pruebas negativas

- Retirando `/connect/revoke` del v2, el script detecta
  `api-path-removed-without-deprecation` y el cambio esperado ausente;
  termina con código 1.
- Con una versión distinta de oasdiff, termina con código 1.
- Un ejecutable incorrecto se rechaza antes de comparar.

## 4. CI real

| Elemento | Resultado |
| --- | --- |
| CI del PR #36 | [48836990311](https://github.com/adrianpascualdev/DCU/actions/runs/48836990311): success |
| CI posterior a la fusión (`5f55ad8`) | [48853011068](https://github.com/adrianpascualdev/DCU/actions/runs/48853011068): success |

Pasos observados en el run posterior a la fusión:

- `Instalar oasdiff 1.43.0 (versión fijada)`: success.
- `Comparar 1.0.0 con 2.0.0 (informativo)`: success.
- `Detectar cambios incompatibles del contrato`: success.

## 5. Conclusión

T078 queda completada: CI valida el contrato 2.0.0 con Redocly y oasdiff fijado,
detecta los cuatro cambios intencionados por identificador y operación, y falla
ante errores de ejecución o cambios inesperados. No se han cerrado otras tareas.
