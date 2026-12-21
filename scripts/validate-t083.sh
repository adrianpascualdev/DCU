#!/usr/bin/env bash
set -euo pipefail

# Ejecuta la matriz HTTP T083 (34 casos) contra un host local real.
# Conserva los 33 casos originales y añade A35 (cookie de sesión dedicada).
#
# Requisitos:
#   - SDK/runtime .NET 10.0.405/10.0.16 (o compatible con global.json)
#   - curl y python3
#   - Secretos locales de los clientes de servicio en:
#       G1_T083_G3_SECRET
#       G1_T083_G4_SECRET
#
# El host se arranca en Development con los clientes intergrupales de
# appsettings.Development.json. No se versionan secretos ni se crean recursos.
#
# Uso:
#   G1_T083_G3_SECRET=... G1_T083_G4_SECRET=... bash scripts/validate-t083.sh

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
HOST_PROJECT="$ROOT_DIR/src/G1.Identity.Mock/G1.Identity.Mock.csproj"
HOST_DLL="$ROOT_DIR/src/G1.Identity.Mock/bin/Release/net10.0/G1.Identity.Mock.dll"
PORT="${G1_T083_PORT:-7180}"
BASE_URL="${G1_T083_BASE_URL:-https://localhost:${PORT}}"
LOG_FILE="$(mktemp -t g1-t083-host.XXXXXX.log)"

if ! command -v dotnet >/dev/null 2>&1; then
    export PATH="$HOME/.dotnet:$PATH"
fi
for tool in dotnet curl python3; do
    if ! command -v "$tool" >/dev/null 2>&1; then
        echo "Falta la herramienta requerida: $tool" >&2
        exit 1
    fi
done
: "${G1_T083_G3_SECRET:?Define G1_T083_G3_SECRET para g3-service}"
: "${G1_T083_G4_SECRET:?Define G1_T083_G4_SECRET para g4-service}"

echo "Compilando el host en Release..." >&2
dotnet build "$HOST_PROJECT" --configuration Release -v quiet >/dev/null

echo "Arrancando el host en $BASE_URL (Development)..." >&2
(
    cd "$ROOT_DIR/src/G1.Identity.Mock"
    ASPNETCORE_ENVIRONMENT=Development \
    ASPNETCORE_URLS="$BASE_URL" \
    Identity__IntegrationClients__ServiceClients__0__ClientSecret="$G1_T083_G3_SECRET" \
    Identity__IntegrationClients__ServiceClients__1__ClientSecret="$G1_T083_G4_SECRET" \
    dotnet "$HOST_DLL"
) >"$LOG_FILE" 2>&1 &
HOST_PID=$!

cleanup() {
    kill "$HOST_PID" >/dev/null 2>&1 || true
    wait "$HOST_PID" >/dev/null 2>&1 || true
}
trap cleanup EXIT

ready=false
for _ in $(seq 1 60); do
    if curl -fsSk "$BASE_URL/openapi/v1.json" >/dev/null 2>&1; then
        ready=true
        break
    fi
    if ! kill -0 "$HOST_PID" >/dev/null 2>&1; then
        echo "El host terminó antes de estar listo. Log:" >&2
        cat "$LOG_FILE" >&2
        exit 1
    fi
    sleep 1
done
if [ "$ready" != true ]; then
    echo "El host no respondió en $BASE_URL. Log:" >&2
    cat "$LOG_FILE" >&2
    exit 1
fi

G1_T083_BASE_URL="$BASE_URL" python3 "$ROOT_DIR/scripts/t083-matrix.py"
