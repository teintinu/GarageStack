#!/usr/bin/env bash
# Publica a API (com as mudanças deste repositório) para linux/amd64, cria a imagem
# garagestack-api:teintinu e importa no containerd do control plane e do worker.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
DOTNET="${DOTNET:-}"
if [ -z "$DOTNET" ]; then
  if [ -x "$ROOT/.llm-tmp/dotnet/dotnet" ]; then DOTNET="$ROOT/.llm-tmp/dotnet/dotnet"; else DOTNET="dotnet"; fi
fi
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$DOTNET")}"
export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-$ROOT/.llm-tmp/dotnet-home}"
export NUGET_PACKAGES="${NUGET_PACKAGES:-$ROOT/.llm-tmp/nuget}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
mkdir -p "$ROOT/.llm-tmp" "$DOTNET_CLI_HOME" "$NUGET_PACKAGES"

rm -rf "$ROOT/.llm-tmp/publish-api" "$ROOT/.llm-tmp/api-image"
mkdir -p "$ROOT/.llm-tmp/publish-api" "$ROOT/.llm-tmp/api-image"
"$DOTNET" publish src/GarageStack.Api/GarageStack.Api.csproj -c Release -o "$ROOT/.llm-tmp/publish-api" /p:MinVerVersionOverride=0.38.1
cp src/GarageStack.Api/docker-entrypoint.sh "$ROOT/.llm-tmp/api-image/docker-entrypoint.sh"
cp -R "$ROOT/.llm-tmp/publish-api" "$ROOT/.llm-tmp/api-image/publish-api"
cat > "$ROOT/.llm-tmp/api-image/Dockerfile" <<'DOCKER'
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine-extra AS runtime
WORKDIR /app
RUN apk upgrade --no-cache && apk add --no-cache krb5-libs setpriv
COPY publish-api/ /app/
COPY --chmod=755 docker-entrypoint.sh /docker-entrypoint.sh
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --start-period=15s --retries=5 \
	CMD wget --quiet --tries=1 --spider http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["/docker-entrypoint.sh"]
DOCKER
printf '*\n!Dockerfile\n!docker-entrypoint.sh\n!publish-api\n!publish-api/**\n' > "$ROOT/.llm-tmp/api-image/.dockerignore"
docker buildx build --platform linux/amd64 --provenance=false -f "$ROOT/.llm-tmp/api-image/Dockerfile" -t garagestack-api:teintinu --load "$ROOT/.llm-tmp/api-image"

import_node() {
  local host="$1"
  echo "Importando imagem em $host"
  docker save garagestack-api:teintinu | gzip -1 | docker exec -i "${SSH_CONTAINER:-teintinu-net-app-1}" ssh -T \
    -o BatchMode=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile=/data/ssh/known_hosts \
    -i /data/ssh/id_ed25519 "${SERVER_USER:-root}@$host" 'gunzip | k3s ctr images import -'
}
import_node "${CONTROL_PLANE:-srv1550081.hstgr.cloud}"
import_node "${WORKER:-srv1159895.hstgr.cloud}"
echo "Imagem garagestack-api:teintinu pronta nos dois nós."
