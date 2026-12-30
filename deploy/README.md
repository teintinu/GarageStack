# Deploy do GarageStack no cluster teintinu-net

Arquivos:

- `kubernetes.yaml`: namespace, ConfigMaps, PVCs, Postgres, Mosquitto, gateway SAIC, API, Worker,
  frontend, Ingress e certificado Let's Encrypt.
- `deploy-k8s.sh`: gera o Secret `garagestack-secrets`, aplica o manifesto, reinicia os workloads
  que leem o Secret, republica o registro DNS e mostra o estado final.
- `seed-maintenance.sh`: cria os itens de manutenção do manual da MG4 Urban via API.
- `build-api-image.sh`: publica a API localmente, monta a imagem `garagestack-api:teintinu` e
  importa no containerd dos dois nós.
- `build-frontend-image.sh`: gera o PWA e a imagem `garagestack-frontend:teintinu`, importando
  também nos dois nós.

## Configuração

Valores de configuração podem ficar em `deploy/.env.production` ou no `.env` da raiz; o script lê
primeiro o `deploy/.env.production`. Segredos obrigatórios:

- `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`
- `SAIC_USER`, `SAIC_PASSWORD`
- `MOBILE_DEVICE_TOKEN` (token `gsd_...` do app iPhone)
- opcionais: `OPENCHARGEMAP_API_KEY`, `ABRP_USER_TOKEN`, `BATTERY_CAPACITY_MAPPING`

`OIDC_ALLOWED_EMAILS` é preenchido com o e-mail autorizado (padrão o do proprietário).

## Deploy normal

```bash
./deploy/deploy-k8s.sh
```

## Depois de mudar código do backend

O manifesto usa as imagens locais `garagestack-api:teintinu` e
`garagestack-worker:teintinu`. O script `agent-deploy.sh` monta e importa as duas, além do
frontend; com `--api-only` ele publica API e Worker. Depois de alterar a API manualmente:

```bash
./deploy/build-api-image.sh
./deploy/deploy-k8s.sh
```

O build importa a imagem nos dois nós (control plane e worker); sem isso o pod pode ficar em
`ErrImagePull` quando o agendador escolhe o nó que não tem a imagem. A API roda as migrações do
banco ao iniciar.

O limite global de requisições por minuto é `RATE_LIMIT_GLOBAL_PER_MINUTE` no ConfigMap. O valor
atual, 600, comporta vários PWAs abertos atrás do mesmo IP. Os limites mais rígidos de login,
widget e exportação continuam valendo.

Depois de alterar o Worker, use `./deploy/agent-deploy.sh --api-only --skip-tests` (ou o deploy
completo): ele monta a imagem local do Worker, importa nos dois nós e reinicia o deployment.
Antes a imagem do Worker vinha do GHCR e alterações locais não eram publicadas.

Depois de mudar o frontend/PWA:

```bash
./deploy/build-frontend-image.sh
./deploy/deploy-k8s.sh
```

## Itens de manutenção do manual

```bash
./deploy/seed-maintenance.sh
```

O script usa o token de dispositivo e a API pública. Itens já existentes pelo nome são ignorados.
Ele grava a data e o odômetro atuais como último serviço; ajuste a última revisão real no
GarageStack quando tiver os dados da concessionária.

## Deploy automatizado

Para reunir build, importacao das duas imagens, aplicacao do manifesto e verificacao em um so
comando, use:

```bash
./deploy/agent-deploy.sh
```

O script roda os testes por padrao e os pulos disponiveis sao:

```bash
./deploy/agent-deploy.sh --skip-tests
./deploy/agent-deploy.sh --api-only
./deploy/agent-deploy.sh --frontend-only
```

Ele salva as imagens em `.llm-tmp`, importa nos dois nos com novas tentativas e confere o digest
antes de continuar, executa `deploy-k8s.sh` e espera a pagina e `/ready` responderem 200. O script
nao executa git; commit e push continuam sendo uma decisao separada.

Em redes em que a rota da VPN cobre os IPs dos VPS, o SSH pelo container gerenciador pode
expirar. O script aceita o modo host, que usa a interface fisica (en0):

```bash
SSH_MODE=host SSH_BIND_ADDRESS=$(ipconfig getifaddr en0) ./deploy/agent-deploy.sh
```

`SSH_BIND_ADDRESS` e opcional quando `ipconfig` existe. Se a resolucao local do dominio falhar,
o script confere o site pelo proprio no de controle; `VERIFY_RESOLVE=187.124.248.88` tambem pode
ser usado para forcar o IP do ingress no curl local.

No no worker, os perfis AppArmor do host para `mosquitto` podem bloquear o binario dentro do
container. O manifesto ja roda o Postgres com AppArmor `Unconfined`; o perfil `mosquitto` do host
precisa ficar desabilitado (link em `/etc/apparmor.d/disable`) nesse no.
