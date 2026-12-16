#!/usr/bin/env bash
# Gera o bundle PWA com as mudanças do frontend, cria garagestack-frontend:teintinu e importa a
# imagem no containerd dos dois nós.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT/frontend"
PATH="$ROOT/.llm-tmp/bin:$PATH"
if [ -x "$ROOT/.llm-tmp/bin/pnpm" ]; then :; elif command -v pnpm >/dev/null 2>&1; then :; else
  echo "pnpm não encontrado. Instale pnpm ou use o wrapper em .llm-tmp/bin/pnpm." >&2; exit 1
fi
VITE_APP_VERSION="${VITE_APP_VERSION:-0.38.1}" pnpm run build-only
cd "$ROOT"
rm -rf "$ROOT/.llm-tmp/frontend-image"
mkdir -p "$ROOT/.llm-tmp/frontend-image"
cp -R frontend/dist "$ROOT/.llm-tmp/frontend-image/dist"
cp frontend/nginx.conf frontend/nginx-base-headers.conf frontend/nginx-security-headers.conf frontend/nginx-app.conf "$ROOT/.llm-tmp/frontend-image/"
cat > "$ROOT/.llm-tmp/frontend-image/Dockerfile" <<'DOCKER'
FROM nginx:1.31-alpine-slim AS runtime
RUN apk upgrade --no-cache
COPY dist /usr/share/nginx/html
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY nginx-base-headers.conf /etc/nginx/snippets/garagestack-base-headers.conf
COPY nginx-security-headers.conf /etc/nginx/snippets/garagestack-security-headers.conf
COPY nginx-app.conf /etc/nginx/snippets/garagestack-app.conf
EXPOSE 80
HEALTHCHECK --interval=10s --timeout=5s --start-period=5s --retries=5 \
	CMD wget --quiet --tries=1 --spider http://127.0.0.1/ || exit 1
DOCKER
printf '*\n!Dockerfile\n!dist\n!dist/**\n!nginx.conf\n!nginx-base-headers.conf\n!nginx-security-headers.conf\n!nginx-app.conf\n' > "$ROOT/.llm-tmp/frontend-image/.dockerignore"
docker buildx build --platform linux/amd64 --provenance=false -f "$ROOT/.llm-tmp/frontend-image/Dockerfile" -t garagestack-frontend:teintinu --load "$ROOT/.llm-tmp/frontend-image"
import_node() {
  local host="$1"
  echo "Importando frontend em $host"
  docker save garagestack-frontend:teintinu | gzip -1 | docker exec -i "${SSH_CONTAINER:-teintinu-net-app-1}" ssh -T \
    -o BatchMode=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile=/data/ssh/known_hosts \
    -i /data/ssh/id_ed25519 "${SERVER_USER:-root}@$host" 'gunzip | k3s ctr images import -'
}
import_node "${CONTROL_PLANE:-srv1550081.hstgr.cloud}"
import_node "${WORKER:-srv1159895.hstgr.cloud}"
echo "Imagem garagestack-frontend:teintinu pronta nos dois nós."
