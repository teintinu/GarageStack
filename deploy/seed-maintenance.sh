#!/usr/bin/env bash
# Cria no GarageStack os itens de manutenção do manual da MG4 Urban (revisões, fluidos,
# pneus, equalização). Idempotente: itens com o mesmo nome são ignorados.
# Usa o token de dispositivo do .env e a API pública.
set -euo pipefail
BASE_URL="${BASE_URL:-https://fumaresia.teintinu.com}"
ENV_FILE="${ENV_FILE:-$(cd "$(dirname "$0")/.." && pwd)/.env}"
TOKEN="${MOBILE_DEVICE_TOKEN:-$(grep '^MOBILE_DEVICE_TOKEN=' "$ENV_FILE" | tail -1 | cut -d= -f2- | tr -d '\r')}"
[ -n "$TOKEN" ] || { echo "MOBILE_DEVICE_TOKEN ausente" >&2; exit 1; }

auth=(-H "Authorization: Bearer $TOKEN" -H "Accept: application/json")
vehicles=$(curl -fsS "${auth[@]}" "$BASE_URL/api/vehicles")
VIN=$(printf '%s' "$vehicles" | python3 -c 'import json,sys; print(json.load(sys.stdin)[0]["vin"])')
status=$(curl -fsS "${auth[@]}" "$BASE_URL/api/vehicles/$VIN/status" || true)
ODOMETER=$(printf '%s' "$status" | python3 -c 'import json,sys
try:
    d=json.load(sys.stdin)
    print(d.get("odometerKm") or 0)
except Exception:
    print(0)' )
TODAY=$(date -u +%Y-%m-%dT00:00:00Z)

existing=$(curl -fsS "${auth[@]}" "$BASE_URL/api/vehicles/$VIN/maintenance")
create() { # create <name> <intervalKm or empty> <intervalMonths or empty> <notes>
  local name="$1" km="$2" months="$3" notes="$4"
  if printf '%s' "$existing" | python3 -c 'import json,sys; name=sys.argv[1]; print("yes" if any(i["name"]==name for i in json.load(sys.stdin)) else "no")' "$name" | grep -q yes; then
    echo "ja existe: $name"; return
  fi
  python3 - "$name" "$km" "$months" "$notes" "$TODAY" "$ODOMETER" <<'PY' > /tmp/gs-maintenance-body.json
import json,sys
name,km,months,notes,today,odo=sys.argv[1:]
body={"name":name,"notes":notes,
      "intervalKm": float(km) if km else None,
      "intervalMonths": int(months) if months else None,
      "lastServiceDate": today,
      "lastServiceOdometerKm": float(odo)}
print(json.dumps(body))
PY
  curl -fsS -X POST "${auth[@]}" -H "Content-Type: application/json" \
    --data-binary @/tmp/gs-maintenance-body.json "$BASE_URL/api/vehicles/$VIN/maintenance" >/dev/null
  echo "criado: $name"
}
create "Revisão periódica" 24000 12 "A cada 24.000 km ou 12 meses, o que ocorrer primeiro. Tolerância de 1.000 km ou 1 mês (manual MG4 Urban)."
create "Fluido de freio" 48000 24 "Trocar a cada 48.000 km ou 2 anos, o que ocorrer primeiro."
create "Fluido da transmissão elétrica" 96000 48 "Trocar a cada 96.000 km ou 4 anos, o que ocorrer primeiro."
create "Líquido de arrefecimento" 96000 48 "Trocar a cada 96.000 km ou 4 anos, o que ocorrer primeiro."
create "Filtro do ar-condicionado" 24000 12 "Substituir nas revisões periódicas (24.000 km ou 12 meses)."
create "Pressão dos pneus (2,5 bar a frio)" "" 1 "Conferir mensalmente com os pneus frios: 2,5 bar / 37 psi nas quatro rodas."
create "Equalização da bateria (carga lenta até 100%)" "" 1 "Carga lenta até 100% pelo menos uma vez por mês, conforme o manual."
create "Rodízio, alinhamento e balanceamento" 24000 12 "Verificar em cada revisão; fazer rodízio, alinhamento e balanceamento conforme necessidade."
