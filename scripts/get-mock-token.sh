#!/usr/bin/env bash
# Obtiene un token de usuario del mock de identidad G1 para una persona ficticia, sin navegador.
# Recorre el mismo flujo Authorization Code + PKCE S256 que un frontend. No hay refresh token.
#
# Uso: scripts/get-mock-token.sh [persona] [client_id] [scope]
#   persona    Clave de la persona (por defecto, coach.ana). Lista: GET /api/v1/identity/mock/personas
#   client_id  g2-web, g3-web o g4-web (por defecto, g3-web)
#   scope      Un solo scope de recurso (por defecto, "openid profile socios.api")
#
# Variables opcionales: G1_AUTHORITY (https://localhost:7180),
# G1_REDIRECT_URI (https://localhost:5173/auth/callback),
# G1_INSECURE=1 para aceptar el certificado de desarrollo sin confiar en él.
set -euo pipefail

persona="${1:-coach.ana}"
client_id="${2:-g3-web}"
scope="${3:-openid profile socios.api}"
authority="${G1_AUTHORITY:-https://localhost:7180}"
redirect_uri="${G1_REDIRECT_URI:-https://localhost:5173/auth/callback}"
curl_options=(--silent --show-error)
if [[ "${G1_INSECURE:-0}" == "1" ]]; then
  curl_options+=(--insecure)
fi

base64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }

verifier="$(openssl rand 32 | base64url)"
challenge="$(printf '%s' "$verifier" | openssl dgst -sha256 -binary | base64url)"
state="$(openssl rand 12 | base64url)"
nonce="$(openssl rand 12 | base64url)"

location="$(curl "${curl_options[@]}" --output /dev/null --write-out '%{redirect_url}' --get "$authority/connect/authorize" \
  --data-urlencode "response_type=code" \
  --data-urlencode "client_id=$client_id" \
  --data-urlencode "redirect_uri=$redirect_uri" \
  --data-urlencode "scope=$scope" \
  --data-urlencode "state=$state" \
  --data-urlencode "nonce=$nonce" \
  --data-urlencode "code_challenge=$challenge" \
  --data-urlencode "code_challenge_method=S256" \
  --data-urlencode "mock_persona=$persona")"

code="$(printf '%s' "$location" | sed -n 's/.*[?&]code=\([^&]*\).*/\1/p')"
if [[ -z "$code" ]]; then
  echo "No se ha obtenido código de autorización. Redirección: $location" >&2
  exit 1
fi

curl "${curl_options[@]}" "$authority/connect/token" \
  --data-urlencode "grant_type=authorization_code" \
  --data-urlencode "client_id=$client_id" \
  --data-urlencode "code=$code" \
  --data-urlencode "redirect_uri=$redirect_uri" \
  --data-urlencode "code_verifier=$verifier"
echo
