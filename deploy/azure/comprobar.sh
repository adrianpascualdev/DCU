#!/usr/bin/env bash
# Comprueba un G1 desplegado: discovery, JWKS, acceso restringido, CORS, token de servicio y límite de peticiones.
# Uso: comprobar.sh <authority> <fichero-de-secretos>
# CURL_OPTS añade opciones a curl (por ejemplo, para simular el proxy en local).
set -euo pipefail

authority="${1%/}"
# shellcheck disable=SC1090
source "$2"
base="${G1_BASE_URL:-$authority}"
read -r -a options <<< "${CURL_OPTS:-}"
request() { curl --silent --show-error --max-time 60 "${options[@]}" "$@"; }
status() { request --output /dev/null --write-out '%{http_code}' "$@"; }
check() { if [[ "$2" == "$3" ]]; then echo "  bien  $1"; else echo "  MAL   $1: esperado $2, recibido $3"; failed=1; fi; }
failed=0

echo "==> Comprobando $authority"
for _ in $(seq 1 30); do
  [[ "$(status "$base/.well-known/openid-configuration" 2> /dev/null || true)" == "200" ]] && break
  sleep 5
done

discovery="$(request "$base/.well-known/openid-configuration")"
field() { sed -nE "s/.*\"$1\": *\"([^\"]+)\".*/\1/p" <<< "$(tr -d '\n' <<< "$discovery")"; }
issuer="$(field issuer)"
check "emisor" "$authority" "${issuer%/}"
check "jwks_uri con la URL pública" "$authority/.well-known/jwks.json" "$(field jwks_uri)"
check "token_endpoint con la URL pública" "$authority/connect/token" "$(field token_endpoint)"
check "JWKS" 200 "$(status "$base/.well-known/jwks.json")"
check "selector sin contraseña" 401 "$(status "$base/identity/select-persona")"
check "personas sin contraseña" 401 "$(status "$base/api/v1/identity/mock/personas")"
check "personas con contraseña" 200 "$(status --user "pruebas:$TEST_ACCESS_PASSWORD" "$base/api/v1/identity/mock/personas")"
check "API sin token" 401 "$(status "$base/api/v1/identity/me")"

origin="$(request --output /dev/null --dump-header - --request OPTIONS --header 'Origin: https://localhost:5173' \
  --header 'Access-Control-Request-Method: POST' "$base/connect/token" | tr -d '\r' | sed -nE 's/^access-control-allow-origin: //Ip')"
check "CORS del frontend local" "https://localhost:5173" "$origin"

token="$(request --user "g3-service:$G3_SERVICE_SECRET" --data 'grant_type=client_credentials&scope=identity.api' "$base/connect/token" \
  | sed -nE 's/.*"access_token": *"([^"]+)".*/\1/p')"
check "verificación de identidad con g3-service" 200 \
  "$(status --header "Authorization: Bearer $token" "$base/api/v1/identity/users/usr_coach_ana/verification")"

codes=""
for _ in $(seq 1 12); do codes+="$(status --user "g3-service:$G3_SERVICE_SECRET" --data 'grant_type=client_credentials&scope=identity.api' "$base/connect/token") "; done
check "12 tokens válidos seguidos" 12 "$(grep -o 200 <<< "$codes" | wc -l | tr -d ' ')"

[[ "$failed" == 0 ]] && echo "Todo correcto." || { echo "Hay comprobaciones fallidas." >&2; exit 1; }
