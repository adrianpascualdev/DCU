#!/usr/bin/env bash
# Obtiene un token de servicio del mock de identidad G1 (Client Credentials).
#
# Uso: scripts/get-service-token.sh [client_id] [scope]
#   client_id  g3-service o g4-service (por defecto, g4-service)
#   scope      identity.api, deportiva.api o socios.api (por defecto, identity.api)
#
# El secreto se lee de G1_CLIENT_SECRET; si no existe, se usa el valor de prueba del mock en desarrollo.
# Variables opcionales: G1_AUTHORITY (https://localhost:7180), G1_INSECURE=1.
set -euo pipefail

client_id="${1:-g4-service}"
scope="${2:-identity.api}"
authority="${G1_AUTHORITY:-https://localhost:7180}"
secret="${G1_CLIENT_SECRET:-mock-solo-desarrollo-$client_id}"
curl_options=(--silent --show-error)
if [[ "${G1_INSECURE:-0}" == "1" ]]; then
  curl_options+=(--insecure)
fi

curl "${curl_options[@]}" "$authority/connect/token" \
  --user "$client_id:$secret" \
  --data-urlencode "grant_type=client_credentials" \
  --data-urlencode "scope=$scope"
echo
