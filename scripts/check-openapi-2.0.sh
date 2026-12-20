#!/usr/bin/env bash
set -euo pipefail

# Comparación informativa y reproducible de la actualización 1.0.0 -> 2.0.0.
#
# Los cinco cambios incompatibles intencionados y la corrección pre-publicación
# del 401 de UserInfo están documentados en MIGRATION-v2.md.
# El paso falla si oasdiff no es la versión fijada, hay un error de ejecución o
# aparece un cambio distinto/falta alguno de los seis resultados documentados.
#
# Uso:
#   OASDIFF_BIN=/ruta/oasdiff bash scripts/check-openapi-2.0.sh
#
# Si oasdiff no está en PATH, se puede indicar con OASDIFF_BIN.

BASE="specs/001-g1-identidad-contrato-mock/contracts/openapi.v1.yaml"
REVISION="specs/001-g1-identidad-contrato-mock/contracts/openapi.v2.yaml"
OASDIFF_VERSION="1.43.0"
OASDIFF_BIN="${OASDIFF_BIN:-oasdiff}"

if ! command -v "$OASDIFF_BIN" >/dev/null 2>&1; then
    echo "ERROR: no se encontró oasdiff ${OASDIFF_VERSION}. Instala el binario o define OASDIFF_BIN." >&2
    exit 127
fi

version_output="$("$OASDIFF_BIN" --version 2>&1 || true)"
if [[ "$version_output" != *"$OASDIFF_VERSION"* ]]; then
    echo "ERROR: se exige oasdiff ${OASDIFF_VERSION}; encontrado: ${version_output:-desconocido}." >&2
    exit 1
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# Un código distinto de 0 es un error de ejecución: la versión fijada devuelve 0
# incluso cuando encuentra cambios, de modo que un fallo real no puede confundirse
# con los seis resultados documentados.
if ! "$OASDIFF_BIN" breaking --format json "$BASE" "$REVISION" \
        >"$work/breaking.json" 2>"$work/breaking.err"; then
    echo "ERROR: oasdiff falló al comparar los contratos." >&2
    sed -n '1,20p' "$work/breaking.err" >&2
    exit 1
fi

if [ ! -s "$work/breaking.json" ]; then
    echo "ERROR: oasdiff no devolvió un resultado JSON." >&2
    exit 1
fi

python3 - "$work/breaking.json" <<'PY'
import json
import sys

EXPECTED = [
    # id, operación, operationId, ruta, nivel, fragmentos exigidos en el texto
    ("request-parameter-became-enum", "GET", "authorize", "/connect/authorize", 3, ("client_id",)),
    ("request-property-enum-value-removed", "POST", "revokeToken", "/connect/revoke", 3, ("refresh_token", "token_type_hint")),
    ("request-property-enum-value-removed", "POST", "exchangeToken", "/connect/token", 3, ("refresh_token", "grant_type")),
    ("request-property-removed", "POST", "exchangeToken", "/connect/token", 2, ("refresh_token",)),
    ("api-security-component-api-key-name-changed", None, None, None, 3, ("cookieAuth", "__Host-g1.session", "__Host-g1.api-session")),
    ("response-media-type-removed", "GET", "getUserInfo", "/connect/userinfo", 3, ("application/problem+json", "401")),
]

path = sys.argv[1]
try:
    with open(path, encoding="utf-8") as handle:
        changes = json.load(handle)
except (OSError, json.JSONDecodeError) as error:
    print(f"ERROR: JSON de oasdiff inválido: {error}", file=sys.stderr)
    raise SystemExit(1)

if not isinstance(changes, list):
    print("ERROR: oasdiff no devolvió una lista de cambios.", file=sys.stderr)
    raise SystemExit(1)

pending = list(EXPECTED)
matched = []
unexpected = []

for change in changes:
    if not isinstance(change, dict):
        unexpected.append(change)
        continue

    text = str(change.get("text", ""))
    found = None
    for candidate in pending:
        identifier, operation, operation_id, route, level, tokens = candidate
        if (change.get("id") == identifier
                and change.get("operation") == operation
                and change.get("operationId") == operation_id
                and change.get("path") == route
                and change.get("level") == level
                and all(token in text for token in tokens)):
            found = candidate
            break

    if found is None:
        unexpected.append(change)
    else:
        pending.remove(found)
        matched.append((found, change))

if pending or unexpected:
    if pending:
        print("ERROR: faltan cambios esperados:", file=sys.stderr)
        for identifier, operation, operation_id, route, level, tokens in pending:
            location = f" {operation} {operation_id} {route}" if operation else ""
            print(f"  - {identifier}{location} ({', '.join(tokens)})", file=sys.stderr)
    if unexpected:
        print("ERROR: cambios inesperados detectados por oasdiff:", file=sys.stderr)
        for change in unexpected:
            if isinstance(change, dict):
                print(
                    f"  - {change.get('id')} {change.get('operation')} "
                    f"{change.get('operationId')} {change.get('path')}: {change.get('text')}",
                    file=sys.stderr)
            else:
                print(f"  - {change!r}", file=sys.stderr)
    print(
        "Revisa MIGRATION-v2.md y actualiza la expectativa solo si el cambio está aprobado.",
        file=sys.stderr)
    raise SystemExit(1)

print(f"OK: {len(matched)} cambios conocidos, identificados por regla y operación:")
for (identifier, operation, operation_id, route, level, tokens), change in matched:
    location = f" {operation} {operation_id} {route}" if operation else ""
    print(f"  - {identifier}{location}: {change.get('text')}")
PY
