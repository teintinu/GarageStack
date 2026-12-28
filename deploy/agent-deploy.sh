#!/usr/bin/env bash
# One-command deploy for GarageStack.
#
# It builds the API and frontend from the working tree, imports both images into the containerd
# stores of the control plane and worker (with a retry and digest check), runs deploy-k8s.sh,
# and waits for the deployed page and /ready. It never runs git and never asks for input.
#
# Usage:
#   ./deploy/agent-deploy.sh                 # tests, build both images, deploy, verify
#   ./deploy/agent-deploy.sh --skip-tests    # deploy without running the test suites
#   ./deploy/agent-deploy.sh --api-only      # only the API image
#   ./deploy/agent-deploy.sh --frontend-only # only the frontend image
#   ./deploy/agent-deploy.sh --no-verify     # do not curl the public host afterwards
#
# Environment:
#   VITE_APP_VERSION / APP_VERSION   version stamped into builds (default 0.38.1)
#   CONTROL_PLANE, WORKER            node host names
#   SSH_CONTAINER, SERVER_USER, SSH_KEY
#   GARAGESTACK_HOST                 public host to verify
#   DOCKER_SAVE_TIMEOUT, IMAGE_IMPORT_TIMEOUT, VERIFY_TIMEOUT  seconds
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

export PATH="$ROOT/.llm-tmp/bin:$PATH"
APP_VERSION="${APP_VERSION:-${VITE_APP_VERSION:-0.38.1}}"
CONTROL_PLANE="${CONTROL_PLANE:-srv1550081.hstgr.cloud}"
WORKER="${WORKER:-srv1159895.hstgr.cloud}"
SSH_CONTAINER="${SSH_CONTAINER:-teintinu-net-app-1}"
SERVER_USER="${SERVER_USER:-root}"
SSH_KEY="${SSH_KEY:-/data/ssh/id_ed25519}"
HOST="${GARAGESTACK_HOST:-fumaresia.teintinu.com}"
DOCKER_SAVE_TIMEOUT="${DOCKER_SAVE_TIMEOUT:-900}"
IMAGE_IMPORT_TIMEOUT="${IMAGE_IMPORT_TIMEOUT:-600}"
VERIFY_TIMEOUT="${VERIFY_TIMEOUT:-180}"

skip_tests=false
skip_api=false
skip_frontend=false
verify=true
for arg in "$@"; do
  case "$arg" in
    --skip-tests) skip_tests=true ;;
    --api-only) skip_frontend=true ;;
    --frontend-only) skip_api=true ;;
    --no-verify) verify=false ;;
    -h|--help)
      awk 'NR==1 { next } /^#/ { sub(/^# ?/, ""); print; next } { exit }' "$0"
      exit 0
      ;;
    *) echo "Argumento desconhecido: $arg (use --help)" >&2; exit 2 ;;
  esac
done
if [ "$skip_api" = true ] && [ "$skip_frontend" = true ]; then
  echo "Nada para fazer: --api-only e --frontend-only juntos." >&2
  exit 2
fi

log() { echo; echo "==> $*"; }
die() { echo "[erro] $*" >&2; exit 1; }
require() { command -v "$1" >/dev/null 2>&1 || die "Comando obrigatorio nao encontrado: $1"; }
run_with_timeout() {
  local seconds="$1"; shift
  if command -v timeout >/dev/null 2>&1; then timeout "$seconds" "$@"; else "$@"; fi
}

require docker
require curl
require openssl
docker inspect "$SSH_CONTAINER" >/dev/null 2>&1 || die "Container $SSH_CONTAINER nao esta rodando."

DOTNET="${DOTNET:-}"
if [ -z "$DOTNET" ]; then
  if [ -x "$ROOT/.llm-tmp/dotnet/dotnet" ]; then DOTNET="$ROOT/.llm-tmp/dotnet/dotnet"; else DOTNET="dotnet"; fi
fi
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$DOTNET")}"
export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-$ROOT/.llm-tmp/dotnet-home}"
export NUGET_PACKAGES="${NUGET_PACKAGES:-$ROOT/.llm-tmp/nuget}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
mkdir -p "$ROOT/.llm-tmp" "$DOTNET_CLI_HOME" "$NUGET_PACKAGES"

PNPM="${PNPM:-}"
if [ -x "$ROOT/.llm-tmp/bin/pnpm" ]; then PNPM="$ROOT/.llm-tmp/bin/pnpm"; else PNPM="$(command -v pnpm || true)"; fi
[ -n "$PNPM" ] || die "pnpm nao encontrado."
[ -x "$DOTNET" ] || [ -n "$(command -v "$DOTNET" || true)" ] || die "dotnet nao encontrado."

ssh_node() {
  local host="$1"; shift
  docker exec -i "$SSH_CONTAINER" ssh -T \
    -o BatchMode=yes -o StrictHostKeyChecking=yes \
    -o UserKnownHostsFile=/data/ssh/known_hosts -o ConnectTimeout=20 \
    -i "$SSH_KEY" "${SERVER_USER}@${host}" "$@"
}

if [ "$skip_tests" = false ]; then
  log "Testes do backend"
  "$DOTNET" test --project src/GarageStack.Tests
  log "Checagem do frontend"
  (cd frontend && "$PNPM" check)
fi

if [ "$skip_api" = false ]; then
  log "Build da API $APP_VERSION"
  rm -rf "$ROOT/.llm-tmp/publish-api" "$ROOT/.llm-tmp/api-image"
  mkdir -p "$ROOT/.llm-tmp/publish-api" "$ROOT/.llm-tmp/api-image"
  "$DOTNET" publish src/GarageStack.Api/GarageStack.Api.csproj -c Release \
    -o "$ROOT/.llm-tmp/publish-api" "/p:MinVerVersionOverride=$APP_VERSION"
  cp src/GarageStack.Api/docker-entrypoint.sh "$ROOT/.llm-tmp/api-image/docker-entrypoint.sh"
  cp -R "$ROOT/.llm-tmp/publish-api" "$ROOT/.llm-tmp/api-image/publish-api"
  cat > "$ROOT/.llm-tmp/api-image/Dockerfile" <<'DOCKER'
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine-extra AS runtime
WORKDIR /app
RUN echo "os patch date: local" && apk upgrade --no-cache && apk add --no-cache krb5-libs setpriv
COPY publish-api/ /app/
COPY --chmod=755 docker-entrypoint.sh /docker-entrypoint.sh
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --start-period=15s --retries=5 \
	CMD wget --quiet --tries=1 --spider http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["/docker-entrypoint.sh"]
DOCKER
  printf '*\n!Dockerfile\n!docker-entrypoint.sh\n!publish-api\n!publish-api/**\n' > "$ROOT/.llm-tmp/api-image/.dockerignore"
  docker buildx build --pull=false --platform linux/amd64 --provenance=false \
    -f "$ROOT/.llm-tmp/api-image/Dockerfile" -t garagestack-api:teintinu --load "$ROOT/.llm-tmp/api-image"
fi

if [ "$skip_frontend" = false ]; then
  log "Build do frontend $APP_VERSION"
  (cd frontend && VITE_APP_VERSION="$APP_VERSION" "$PNPM" run build-only)
  rm -rf "$ROOT/.llm-tmp/frontend-image"
  mkdir -p "$ROOT/.llm-tmp/frontend-image"
  cp -R frontend/dist "$ROOT/.llm-tmp/frontend-image/dist"
  cp frontend/nginx.conf frontend/nginx-base-headers.conf frontend/nginx-security-headers.conf frontend/nginx-app.conf \
    "$ROOT/.llm-tmp/frontend-image/"
  cat > "$ROOT/.llm-tmp/frontend-image/Dockerfile" <<'DOCKER'
FROM nginx:1.31-alpine-slim AS runtime
RUN echo "os patch date: local" && apk upgrade --no-cache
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
  docker buildx build --pull=false --platform linux/amd64 --provenance=false \
    -f "$ROOT/.llm-tmp/frontend-image/Dockerfile" -t garagestack-frontend:teintinu --load "$ROOT/.llm-tmp/frontend-image"
fi

save_image() {
  local image="$1" tar="$2"
  log "Salvando $image em $tar"
  rm -f "$tar"
  run_with_timeout "$DOCKER_SAVE_TIMEOUT" docker save "$image" -o "$tar"
  [ -s "$tar" ] || die "Imagem vazia ou nao salva: $tar"
}

import_image_on_nodes() {
  local image="$1" tar="$2"
  local digest
  digest="$(docker image inspect "$image" --format '{{.Id}}')"
  local host attempt
  for host in "$CONTROL_PLANE" "$WORKER"; do
    local ok=false
    for attempt in 1 2 3; do
      log "Importando $image em $host (tentativa $attempt)"
      if run_with_timeout "$IMAGE_IMPORT_TIMEOUT" docker exec -i "$SSH_CONTAINER" ssh -T \
        -o BatchMode=yes -o StrictHostKeyChecking=yes \
        -o UserKnownHostsFile=/data/ssh/known_hosts -o ConnectTimeout=20 \
        -i "$SSH_KEY" "${SERVER_USER}@${host}" 'k3s ctr images import -' < "$tar"; then
        if ssh_node "$host" "k3s ctr images ls | grep -F '$digest' >/dev/null"; then
          ok=true
          break
        fi
        echo "Imagem importada, mas o digest $digest nao apareceu em $host." >&2
      else
        echo "Falha ao importar em $host; tentando de novo." >&2
      fi
      sleep 5
    done
    [ "$ok" = true ] || die "Nao foi possivel importar $image em $host."
  done
  log "Imagem $image presente nos dois nos ($digest)"
}

declare -a images_to_import=()
if [ "$skip_api" = false ]; then
  save_image garagestack-api:teintinu "$ROOT/.llm-tmp/deploy-api.tar"
  images_to_import+=("garagestack-api:teintinu|$ROOT/.llm-tmp/deploy-api.tar")
fi
if [ "$skip_frontend" = false ]; then
  save_image garagestack-frontend:teintinu "$ROOT/.llm-tmp/deploy-frontend.tar"
  images_to_import+=("garagestack-frontend:teintinu|$ROOT/.llm-tmp/deploy-frontend.tar")
fi
for entry in "${images_to_import[@]}"; do
  import_image_on_nodes "${entry%%|*}" "${entry#*|}"
done

log "Aplicando o manifesto e reiniciando os workloads"
GARAGESTACK_HOST="$HOST" "$ROOT/deploy/deploy-k8s.sh"

if [ "$verify" = true ]; then
  log "Verificando https://$HOST"
  code="000"
  deadline=$((SECONDS + VERIFY_TIMEOUT))
  while [ "$SECONDS" -lt "$deadline" ]; do
    code="$(curl -sS -m 15 -o "$ROOT/.llm-tmp/served-index.html" -w '%{http_code}' "https://$HOST/" || true)"
    ready="$(curl -sS -m 15 -o /dev/null -w '%{http_code}' "https://$HOST/ready" || true)"
    if [ "$ready" = "200" ] && [ "$code" = "200" ]; then break; fi
    sleep 4
  done
  [ "$ready" = "200" ] || die "/ready nao respondeu 200 (ultimo: $ready)."
  [ "$code" = "200" ] || die "A pagina inicial nao respondeu 200 (ultimo: $code)."
  if [ "$skip_frontend" = false ]; then
    cmp -s frontend/dist/index.html "$ROOT/.llm-tmp/served-index.html" \
      || die "O index.html servido difere da build atual."
    log "index.html servido confere com a build atual"
  fi
  log "Host verificado: /ready=200 e pagina=200"
fi

commit="$(git -C "$ROOT" rev-parse --short HEAD 2>/dev/null || echo desconhecido)"
log "Deploy concluido (commit $commit, versao $APP_VERSION)"
echo "Lembrete: este script nao executa git add/commit/push."
