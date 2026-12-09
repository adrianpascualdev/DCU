#!/usr/bin/env bash
set -euo pipefail

# Validación local e informativa de la actualización 1.0.0 -> 2.0.0.
# Los cuatro cambios esperados están documentados en:
# specs/001-g1-identidad-contrato-mock/contracts/MIGRATION-v2.md
#
# Uso:
#   OASDIFF_BIN=/ruta/oasdiff bash scripts/check-openapi-2.0.sh
#
# Si oasdiff no está en PATH, se puede indicar con OASDIFF_BIN.

BASE="specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml"
REVISION="specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml"
OASDIFF_BIN="${OASDIFF_BIN:-oasdiff}"

if ! command -v "$OASDIFF_BIN" >/dev/null 2>&1; then
    echo "ERROR: no se encontró oasdiff. Instala el binario o define OASDIFF_BIN." >&2
    exit 127
fi

output="$("$OASDIFF_BIN" breaking "$BASE" "$REVISION")"
printf '%s\n' "$output"

errors=$(printf '%s\n' "$output" | grep -c '^error' || true)
warnings=$(printf '%s\n' "$output" | grep -c '^warning' || true)

if [ "$errors" -ne 3 ] || [ "$warnings" -ne 1 ]; then
    echo "ERROR: se esperaban 3 errores y 1 aviso (4 cambios); obtenidos ${errors} errores y ${warnings} avisos." >&2
    echo "Revisa MIGRATION-v2.md y actualiza la expectativa solo si el cambio está aprobado." >&2
    exit 1
fi

echo "OK: 4 cambios conocidos (3 errores, 1 aviso) y documentados en MIGRATION-v2.md."
