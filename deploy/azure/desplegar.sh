#!/usr/bin/env bash
# Publica G1 en Azure App Service como entorno de integración con personas ficticias.
#
# Uso (Git Bash): deploy/azure/desplegar.sh <nombre-app> [F1|B1] [región]
# Antes: instala Azure CLI y ejecuta "az login". Necesita también el SDK de .NET, Node.js y openssl.
#
# Con SOLO_PREPARAR=1 genera los secretos y el paquete sin tocar Azure.
# Los secretos se guardan fuera del repositorio, en ~/.g1-azure/<nombre-app>.env, y se reutilizan al volver a desplegar.
set -euo pipefail

app="${1:?Indica el nombre de la aplicación, por ejemplo g1-identidad-rugby}"
sku="${2:-F1}"
location="${3:-spaincentral}"
group="${GRUPO:-rg-$app}"
root="$(cd "$(dirname "$0")/../.." && pwd)"
work="$root/artifacts/azure"
secrets="$HOME/.g1-azure/$app.env"

umask 077
mkdir -p "$(dirname "$secrets")"
if [[ ! -f "$secrets" ]]; then
  # genpkey en DER escribe PKCS#1 en algunas versiones: se convierte siempre a PKCS#8.
  new_key() {
    openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 2> /dev/null \
      | openssl pkcs8 -topk8 -nocrypt -outform DER | openssl base64 -A
  }
  {
    echo "SIGNING_KEY='$(new_key)'"
    echo "ENCRYPTION_KEY='$(new_key)'"
    echo "TEST_ACCESS_PASSWORD='$(openssl rand -hex 12)'"
    echo "G3_SERVICE_SECRET='$(openssl rand -hex 32)'"
    echo "G4_SERVICE_SECRET='$(openssl rand -hex 32)'"
  } > "$secrets.tmp"
  mv "$secrets.tmp" "$secrets"
fi
# shellcheck disable=SC1090
source "$secrets"

echo "==> Compilando"
(cd "$root/src/G1.Identity.Mock.Ui" && npm ci --no-audit --no-fund && npm run build)
rm -rf "$work"
mkdir -p "$work"
dotnet publish "$root/src/G1.Identity.Mock" -c Release -o "$work/app"
cp "$root/deploy/azure/clientes.json" "$work/app/appsettings.Testing.json"
test -f "$work/app/wwwroot/selector/index.html" || { echo "Falta el selector en el paquete." >&2; exit 1; }

if [[ "${SOLO_PREPARAR:-0}" == "1" ]]; then
  echo "Paquete listo en $work/app. No se ha tocado Azure."
  exit 0
fi

command -v az > /dev/null || { echo "Falta Azure CLI (az)." >&2; exit 1; }
echo "==> Suscripción: $(az account show --query name -o tsv)"
read -r -p "Se creará o actualizará '$app' ($sku, $location) en esa suscripción. ¿Continuar? [s/N] " answer
[[ "$answer" == "s" ]] || exit 1

echo "==> Infraestructura"
az provider register --namespace Microsoft.Web --wait
az group create --name "$group" --location "$location" --output none
# Los secretos van en un fichero temporal: en la línea de órdenes serían visibles para otros procesos.
parameters="$work/parametros.json"
trap 'rm -f "$parameters"' EXIT
cat > "$parameters" <<JSON
{
  "\$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#",
  "contentVersion": "1.0.0.0",
  "parameters": {
    "appName": { "value": "$app" },
    "sku": { "value": "$sku" },
    "signingKey": { "value": "$SIGNING_KEY" },
    "encryptionKey": { "value": "$ENCRYPTION_KEY" },
    "testAccessPassword": { "value": "$TEST_ACCESS_PASSWORD" },
    "g3ServiceSecret": { "value": "$G3_SERVICE_SECRET" },
    "g4ServiceSecret": { "value": "$G4_SERVICE_SECRET" }
  }
}
JSON
authority="$(cd "$root/deploy/azure" && az deployment group create --resource-group "$group" --template-file main.bicep \
  --parameters "@../../artifacts/azure/parametros.json" --query properties.outputs.authority.value -o tsv | tr -d '\r')"

echo "==> Publicación"
(cd "$work/app" && if command -v zip > /dev/null; then zip -qr ../app.zip .; else python -m zipfile -c ../app.zip ./*; fi)
(cd "$work" && az webapp deploy --resource-group "$group" --name "$app" --src-path app.zip --type zip --output none)

"$root/deploy/azure/comprobar.sh" "$authority" "$secrets"
cat <<TEXT

G1 publicado.
  Authority para G2, G3 y G4: $authority
  Contraseña de pruebas y secretos de servicio: $secrets (compártelos solo por privado)
  Para borrarlo todo: az group delete --name $group
TEXT
