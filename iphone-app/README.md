# Fumaresia para iPhone

App nativo SwiftUI para o meu MG4 Urban 54 kWh, falando com o GarageStack em
`https://fumaresia.teintinu.com` com um token de dispositivo com escrita. O token fica
compilado em `Shared/AppConfig.swift`; o app não é para a App Store e usa conta Apple gratuita,
então precisa ser reinstalado a cada 7 dias.

## O que o app faz

- **Modos separados**: parado, parado conectado sem carregar, dirigindo e carregando.
- **Alertas de segurança no servidor** (o iPhone não é confiável para timer em segundo plano):
  - banco ou volante aquecido com temperatura interna acima de 25 °C: alerta com contagem de
    30 segundos e desligamento automático se não houver resposta;
  - carro parado e destrancado: alerta com contagem de 30 segundos e trancamento automático;
  - farol baixo apagado em movimento: alerta sem comando automático.
- **Carregando**:
  - calculadora de tempo e custo com taxa de ativação, R$/kWh, ociosidade por minuto e carência;
  - meta de 80% em carga rápida ou 100% em carga lenta, com parada automática opcional no servidor;
  - Live Activity na tela de bloqueio e na Dynamic Island com botão **Parar carregamento**;
  - histórico de planos e custos no GarageStack;
  - resumo de tarifa para compartilhar e links para Open Charge Map e PlugShare (as APIs
    públicas desses serviços são somente leitura para tarifas; não há envio automático).
- **Dirigindo**: previsão de autonomia em 70, 80, 90, 100, 110 e 120 km/h usando modelo
  aerodinâmico do MG4 Urban (Cd 0,27, área frontal 2,26 m², massa 1.584 kg com motorista,
  rolamento 0,011, eficiência 0,86) calibrado pelo consumo diário real dos últimos 90 dias.
- **Cuidados**: itens de manutenção do manual (revisão 24.000 km/12 meses, fluidos, filtro,
  pressão dos pneus 2,5 bar a frio, equalização mensal etc.) e dicas do manual da MG4 Urban.

## Limitações importantes com conta Apple gratuita

- O app expira em 7 dias e precisa ser reinstalado pelo Xcode (conectar o iPhone e dar Run).
- Não há push remoto por APNs. O servidor toma as decisões de segurança mesmo com o iPhone
  desligado; os alertas aparecem no app enquanto ele está aberto e por notificação local
  enquanto o iOS permite ao app executar em segundo plano. Para push confiável sem conta paga,
  o caminho seria instalar o PWA do GarageStack (Web Push já ativo) ou ter conta paga da Apple.
- A Live Activity é iniciada pelo app quando ele percebe a recarga. O botão de parar funciona
  sem abrir o app, mas a atualização contínua dos números na tela de bloqueio depende de o app
  estar ativo (sem push).

## Compilar e instalar no iPhone (conta gratuita)

1. No Mac, tenha o Xcode aberto uma vez e faça login da sua Apple ID em
   **Xcode > Settings > Accounts**.
2. Gere o projeto, se ainda não existir:
   ```bash
   cd iphone-app
   xcodegen generate
   open Fumaresia.xcodeproj
   ```
3. No Xcode, selecione o projeto **Fumaresia**, target **Fumaresia**, aba
   **Signing & Capabilities**:
   - marque **Automatically manage signing**;
   - escolha seu **Team** (Personal Team);
   - se o bundle ID `com.teintinu.fumaresia` já estiver em uso na sua conta, troque para algo
     único, por exemplo `com.teintinu.fumaresia.iphone`, e faça o mesmo no target
     **FumaresiaWidget** (`...widget`).
4. Conecte o iPhone por cabo, confie no computador quando o iPhone perguntar e aguarde o
   aparelho aparecer na lista de destinos do Xcode.
5. Ative o **Modo Desenvolvedor** no iPhone, se ainda não estiver ativo:
   - em **Ajustes > Privacidade e Segurança > Modo Desenvolvedor** ligue a chave (ela aparece
     depois que o iPhone é conectado ao Xcode; se não aparecer, tente rodar o projeto uma vez e
     reconecte);
   - reinicie o iPhone e confirme a ativação com a senha do aparelho.
6. No Xcode, escolha o iPhone como destino e pressione **Run** (⌘R). Na primeira vez o iPhone
   pede para confiar no desenvolvedor em **Ajustes > Geral > VPN e Gestão de Dispositivos >
   confiar na sua Apple ID**.
7. Abra o Fumaresia, permita notificações e pronto. A cada 7 dias, reconecte o iPhone ao Mac e
   rode de novo pelo Xcode para renovar.

Para compilar apenas no simulador (sem assinatura), a partir de `iphone-app`:

```bash
xcodebuild -project Fumaresia.xcodeproj -scheme Fumaresia -sdk iphonesimulator \
  -destination 'generic/platform=iOS Simulator' -configuration Debug \
  -derivedDataPath ../.llm-tmp/DerivedData CODE_SIGNING_ALLOWED=NO ARCHS=arm64 \
  ONLY_ACTIVE_ARCH=YES build
```

## Backend

O app usa as mudanças feitas no GarageStack:

- `MOBILE_DEVICE_TOKEN` (prefixo `gsd_`) autentica o app como usuário com escrita, separado dos
  tokens de API somente leitura;
- `/api/vehicles/{vin}/safety` lista e cancela alertas com prazo de 30 segundos;
- `/api/vehicles/{vin}/charging-plans` guarda meta, tarifas, histórico e para a recarga no alvo.

O token está em `Shared/AppConfig.swift` e no `.env` do repositório (fora do git). Trocar o
token exige atualizar os dois lados, rodar `deploy/deploy-k8s.sh` e reinstalar o app. Não
compartilhe o projeto compilado com terceiros: o token dentro dele controla o carro.
