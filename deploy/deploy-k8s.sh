#!/usr/bin/env bash
#
# Deploy do GarageStack no cluster teintinu-net (k3s + Traefik + cert-manager).
#
# REGRAS
#   - Rode SOMENTE a mao, quando o deploy for pedido.
#   - O script nunca executa git.
#   - Segredos vem de deploy/.env.production e viram o Secret
#     "garagestack-secrets" no namespace garagestack; nada secreto entra no
#     manifesto nem no repositorio.
#
# Uso:
#   ./deploy/deploy-k8s.sh            # cria/atualiza segredo e aplica tudo
#   ./deploy/deploy-k8s.sh --dry-run  # so mostra o que seria aplicado
#
# Variaveis esperadas em deploy/.env.production (ou no ambiente):
#   OIDC_CLIENT_ID, OIDC_CLIENT_SECRET
#   OPCIONAIS: GARAGESTACK_HOST (padrao fumaresia.teintinu.com),
#              OIDC_ALLOWED_EMAILS (padrao josefernandotolentino@gmail.com),
#              SAIC_USER, SAIC_PASSWORD (padrao: lidos do .env do repositorio),
#              POSTGRES_PASSWORD, MQTT_BROKER_PASSWORD (gerados na primeira vez)
#
set -euo pipefail

DEPLOY_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$DEPLOY_DIR/.." && pwd)"
ENV_FILE="${ENV_FILE:-$DEPLOY_DIR/.env.production}"
REPO_ENV="${REPO_ENV:-$REPO_ROOT/.env}"
MANIFEST="$DEPLOY_DIR/kubernetes.yaml"

SSH_CONTAINER="${SSH_CONTAINER:-teintinu-net-app-1}"
SERVER_USER="${SERVER_USER:-root}"
SERVER_HOST="${SERVER_HOST:-srv1550081.hstgr.cloud}"
SSH_KEY="${SSH_KEY:-/data/ssh/id_ed25519}"
SSH_MODE="${SSH_MODE:-container}"
SSH_BIND_ADDRESS="${SSH_BIND_ADDRESS:-}"
KNOWN_HOSTS="${KNOWN_HOSTS:-/data/ssh/known_hosts}"
NAMESPACE="${NAMESPACE:-garagestack}"
DNS_RECONCILE="${DNS_RECONCILE:-1}"

dry_run=false
for arg in "$@"; do
  case "$arg" in
    --dry-run) dry_run=true ;;
    -h|--help) echo "Uso: ./deploy/deploy-k8s.sh [--dry-run]"; exit 0 ;;
    *) echo "Argumento desconhecido: $arg" >&2; exit 2 ;;
  esac
done

log() { echo; echo "==> $*"; }
die() { echo "[erro] $*" >&2; exit 1; }

env_get() { # env_get <arquivo> <chave>
  local file="$1" key="$2" value=""
  if [ -f "$file" ]; then
    value="$(grep -E "^${key}=" "$file" | tail -1 | cut -d= -f2- | sed 's/^"//; s/"$//' | tr -d '\r' || true)"
  fi
  printf '%s' "$value"
}

# Valores de configuracao do usuario podem vir de deploy/.env.production ou do .env
# da raiz do repositorio. O primeiro que estiver preenchido vence.
config_get() { # config_get <chave>
  local key="$1" value=""
  value="$(env_get "$ENV_FILE" "$key")"
  if [ -z "$value" ]; then
    value="$(env_get "$REPO_ENV" "$key")"
  fi
  printf '%s' "$value"
}

[ -f "$MANIFEST" ] || die "Manifesto nao encontrado: $MANIFEST"
[ -f "$ENV_FILE" ] || die "Crie $ENV_FILE com OIDC_CLIENT_ID e OIDC_CLIENT_SECRET."
chmod 600 "$ENV_FILE" 2>/dev/null || true

HOST="${GARAGESTACK_HOST:-$(config_get GARAGESTACK_HOST)}"
HOST="${HOST:-fumaresia.teintinu.com}"
ALLOWED_EMAILS="${OIDC_ALLOWED_EMAILS:-$(config_get OIDC_ALLOWED_EMAILS)}"
ALLOWED_EMAILS="${ALLOWED_EMAILS:-josefernandotolentino@gmail.com}"
OIDC_CLIENT_ID="${OIDC_CLIENT_ID:-$(config_get OIDC_CLIENT_ID)}"
OIDC_CLIENT_SECRET="${OIDC_CLIENT_SECRET:-$(config_get OIDC_CLIENT_SECRET)}"
SAIC_USER="${SAIC_USER:-$(config_get SAIC_USER)}"
SAIC_PASSWORD="${SAIC_PASSWORD:-$(config_get SAIC_PASSWORD)}"
BATTERY_CAPACITY_MAPPING="${BATTERY_CAPACITY_MAPPING:-$(config_get BATTERY_CAPACITY_MAPPING)}"
VAPID_PUBLIC_KEY="${VAPID_PUBLIC_KEY:-$(config_get VAPID_PUBLIC_KEY)}"
VAPID_PRIVATE_KEY="${VAPID_PRIVATE_KEY:-$(config_get VAPID_PRIVATE_KEY)}"
VAPID_SUBJECT="${VAPID_SUBJECT:-$(config_get VAPID_SUBJECT)}"
VAPID_SUBJECT="${VAPID_SUBJECT:-mailto:$ALLOWED_EMAILS}"
OPENCHARGEMAP_API_KEY="${OPENCHARGEMAP_API_KEY:-$(config_get OPENCHARGEMAP_API_KEY)}"
ABRP_USER_TOKEN="${ABRP_USER_TOKEN:-$(config_get ABRP_USER_TOKEN)}"
MOBILE_DEVICE_TOKEN="${MOBILE_DEVICE_TOKEN:-$(config_get MOBILE_DEVICE_TOKEN)}"
# Aceita so o token; o gateway espera VIN=token. Usa o VIN do mapeamento de bateria.
if [ -n "$ABRP_USER_TOKEN" ] && [[ "$ABRP_USER_TOKEN" != *=* ]] && [ -n "$BATTERY_CAPACITY_MAPPING" ]; then
  ABRP_USER_TOKEN="${BATTERY_CAPACITY_MAPPING%%=*}=$ABRP_USER_TOKEN"
fi

[ -n "$OIDC_CLIENT_ID" ] || die "OIDC_CLIENT_ID vazio em $ENV_FILE."
[ -n "$OIDC_CLIENT_SECRET" ] || die "OIDC_CLIENT_SECRET vazio em $ENV_FILE."
[ -n "$SAIC_USER" ] || die "SAIC_USER nao encontrado em $ENV_FILE nem em $REPO_ENV."
[ -n "$SAIC_PASSWORD" ] || die "SAIC_PASSWORD nao encontrado em $ENV_FILE nem em $REPO_ENV."

# Senhas internas: geradas uma vez e guardadas apenas no arquivo local (gitignored).
POSTGRES_PASSWORD="$(env_get "$ENV_FILE" POSTGRES_PASSWORD)"
if [ -z "$POSTGRES_PASSWORD" ]; then
  POSTGRES_PASSWORD="$(openssl rand -hex 24)"
  printf 'POSTGRES_PASSWORD=%s\n' "$POSTGRES_PASSWORD" >> "$ENV_FILE"
fi
MQTT_BROKER_PASSWORD="$(env_get "$ENV_FILE" MQTT_BROKER_PASSWORD)"
if [ -z "$MQTT_BROKER_PASSWORD" ]; then
  MQTT_BROKER_PASSWORD="$(openssl rand -hex 24)"
  printf 'MQTT_BROKER_PASSWORD=%s\n' "$MQTT_BROKER_PASSWORD" >> "$ENV_FILE"
fi

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

remote() {
  if [ "$SSH_MODE" = "host" ]; then
    local bind_args=()
    [ -n "$SSH_BIND_ADDRESS" ] && bind_args=(-b "$SSH_BIND_ADDRESS")
    ssh -T "${bind_args[@]}" \
      -o BatchMode=yes -o StrictHostKeyChecking=yes \
      -o UserKnownHostsFile="$KNOWN_HOSTS" -o ConnectTimeout=20 \
      -i "$SSH_KEY" "$SERVER_USER@$SERVER_HOST" "$@"
  else
    docker exec -i "$SSH_CONTAINER" ssh -T \
      -o BatchMode=yes -o StrictHostKeyChecking=yes \
      -o UserKnownHostsFile="$KNOWN_HOSTS" -o ConnectTimeout=20 \
      -i "$SSH_KEY" "$SERVER_USER@$SERVER_HOST" "$@"
  fi
}

require() { command -v "$1" >/dev/null 2>&1 || die "Comando obrigatorio nao encontrado: $1"; }
require docker
require kubectl
require openssl
docker inspect "$SSH_CONTAINER" >/dev/null 2>&1 || die "Container $SSH_CONTAINER nao esta rodando."

log "Renderizando manifesto (host $HOST)"
sed -e "s|__HOST__|$HOST|g" -e "s|__ALLOWED_EMAILS__|$ALLOWED_EMAILS|g" -e "s|__BATTERY_CAPACITY_MAPPING__|$BATTERY_CAPACITY_MAPPING|g" -e "s|__VAPID_SUBJECT__|$VAPID_SUBJECT|g" "$MANIFEST" > "$TMP_DIR/kubernetes.yaml"

log "Gerando Secret garagestack-secrets (valores nunca vao para o disco do cluster)"
kubectl -n "$NAMESPACE" create secret generic garagestack-secrets \
  --from-literal=POSTGRES_PASSWORD="$POSTGRES_PASSWORD" \
  --from-literal=MQTT_BROKER_PASSWORD="$MQTT_BROKER_PASSWORD" \
  --from-literal=SAIC_USER="$SAIC_USER" \
  --from-literal=SAIC_PASSWORD="$SAIC_PASSWORD" \
  --from-literal=OIDC_CLIENT_ID="$OIDC_CLIENT_ID" \
  --from-literal=OIDC_CLIENT_SECRET="$OIDC_CLIENT_SECRET" \
  --from-literal=VAPID_PUBLIC_KEY="$VAPID_PUBLIC_KEY" \
  --from-literal=VAPID_PRIVATE_KEY="$VAPID_PRIVATE_KEY" \
  --from-literal=OPENCHARGEMAP_API_KEY="$OPENCHARGEMAP_API_KEY" \
  --from-literal=ABRP_USER_TOKEN="$ABRP_USER_TOKEN" \
  --from-literal=MOBILE_DEVICE_TOKEN="$MOBILE_DEVICE_TOKEN" \
  --dry-run=client -o yaml > "$TMP_DIR/secret.yaml"

if [ "$dry_run" = true ]; then
  log "Dry-run: nada sera aplicado"
  echo "Namespace: $NAMESPACE"
  echo "Host: https://$HOST"
  echo "E-mails permitidos: $ALLOWED_EMAILS"
  echo "Manifesto renderizado: $TMP_DIR/kubernetes.yaml"
  mkdir -p "$REPO_ROOT/.llm-tmp"
  cp "$TMP_DIR/kubernetes.yaml" "$REPO_ROOT/.llm-tmp/garagestack-rendered.yaml"
  echo "Copia em $REPO_ROOT/.llm-tmp/garagestack-rendered.yaml (gitignored)"
  exit 0
fi

log "Garantindo namespace $NAMESPACE"
printf 'apiVersion: v1\nkind: Namespace\nmetadata:\n  name: %s\n' "$NAMESPACE" | remote "k3s kubectl apply -f -"

log "Aplicando Secret"
remote "k3s kubectl apply -f -" < "$TMP_DIR/secret.yaml"

log "Aplicando manifesto"
remote "k3s kubectl apply -f -" < "$TMP_DIR/kubernetes.yaml"

log "Reiniciando os workloads que leem o Secret e a imagem local do frontend"
remote "k3s kubectl -n $NAMESPACE rollout restart deployment/api deployment/worker deployment/saic-mqtt-gateway deployment/frontend"

log "Aguardando os deployments ficarem prontos"
remote "k3s kubectl -n $NAMESPACE rollout status deployment/mosquitto --timeout=180s"
remote "k3s kubectl -n $NAMESPACE rollout status statefulset/postgres --timeout=300s"
remote "k3s kubectl -n $NAMESPACE rollout status deployment/api --timeout=420s" || true
remote "k3s kubectl -n $NAMESPACE rollout status deployment/worker --timeout=300s"
remote "k3s kubectl -n $NAMESPACE rollout status deployment/saic-mqtt-gateway --timeout=180s"
remote "k3s kubectl -n $NAMESPACE rollout status deployment/frontend --timeout=180s"

if [ "$DNS_RECONCILE" = "1" ]; then
  log "Publicando o registro A $HOST na zona teintinu.com (reconciliador do gerenciador)"
  cat > "$TMP_DIR/reconcile.ts" <<JS
import { createInventory } from "/workspace/src/inventory.ts";
import { reconcileProjectDns } from "/workspace/src/project-dns.ts";

const inventory = createInventory();
try {
  const result = await reconcileProjectDns({
    inventory,
    target: { projectId: "garagestack", hostname: "${HOST}", zone: "teintinu.com" },
  });
  console.log(JSON.stringify(result.status, null, 2));
} finally {
  inventory.close();
}
JS
  docker exec -i "$SSH_CONTAINER" sh -c 'cat > /tmp/reconcile-garagestack.ts' < "$TMP_DIR/reconcile.ts"
  docker exec "$SSH_CONTAINER" sh -c 'cd /workspace && bun /tmp/reconcile-garagestack.ts'
  docker exec "$SSH_CONTAINER" rm -f /tmp/reconcile-garagestack.ts
fi

log "Estado final"
remote "k3s kubectl -n $NAMESPACE get pods,svc,ingress,pvc"
echo
echo "URL: https://$HOST"
echo "Depois do certificado: curl -fsS https://$HOST/health && curl -fsS https://$HOST/ready"
