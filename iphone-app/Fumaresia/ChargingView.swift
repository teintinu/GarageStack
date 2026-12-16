import SwiftUI

struct ChargingView: View {
    @EnvironmentObject private var model: AppModel
    @State private var confirmStop = false

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 12) {
                    if let status = model.status {
                        summaryCard(status)
                        inputsCard
                        estimateCard(status)
                        actionsCard(status)
                        priceReportCard(status)
                    } else {
                        ProgressView("Lendo o estado do carro...")
                            .padding(.top, 60)
                    }
                    if let error = model.errorMessage {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }
                    if let message = model.actionMessage {
                        Text(message)
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                    }
                    historySection
                }
                .padding()
            }
            .navigationTitle("Recarga")
            .confirmationDialog("Parar o carregamento agora?", isPresented: $confirmStop, titleVisibility: .visible) {
                Button("Parar carregamento", role: .destructive) {
                    Task { await model.stopCharging() }
                }
                Button("Cancelar", role: .cancel) {}
            }
        }
    }

    private func summaryCard(_ status: TelemetrySnapshot) -> some View {
        Card {
            HStack {
                Label(status.mode.title, systemImage: status.mode.symbol)
                    .font(.headline)
                Spacer()
                Text(Formatting.value(status.evSocPercent, suffix: "%"))
                    .font(.title.bold())
            }
            ProgressView(value: min(max((status.evSocPercent ?? 0) / 100, 0), 1))
                .tint(.green)
            TitleValue(title: "Potência atual", value: status.chargingPowerKw > 0.05 ? Formatting.value(status.chargingPowerKw, digits: 1, suffix: " kW") : "sem dados")
            if let type = model.detectedChargerType {
                TitleValue(title: "Carga detectada", value: type == "fast" ? "rápida (> 11 kW)" : "lenta (até 11 kW)")
            } else if status.mode == .charging {
                Text("Aguardando a potência estabilizar para detectar carga rápida ou lenta...")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
            if let plan = model.activePlan {
                TitleValue(title: "Plano ativo", value: "meta \(Int(plan.targetSocPercent))% · \(plan.autoStop ? "para sozinho" : "não para sozinho")")
                if plan.targetReached {
                    Text("Meta atingida.")
                        .font(.footnote)
                        .foregroundStyle(.green)
                }
            }
        }
    }

    private var inputsCard: some View {
        Card {
            Text("Tarifas do posto")
                .font(.headline)
            field("Taxa de ativação (R$)", text: $model.activationFeeText)
            field("Preço por kWh (R$)", text: $model.pricePerKwhText)
            field("Ociosidade por minuto (R$)", text: $model.idlePriceText)
            field("Carência de ociosidade (min)", text: $model.graceMinutesText)
            field("Potência para previsão (kW), opcional", text: $model.powerOverrideText)
            Picker("Carregar até", selection: $model.targetSocPercent) {
                Text("80%").tag(80.0)
                Text("100%").tag(100.0)
            }
            .pickerStyle(.segmented)
            Toggle("Parar sozinho ao atingir a meta", isOn: $model.autoStop)
            Text("O padrão é 80% em carga rápida e 100% em carga lenta. Ao detectar carga lenta com a equalização em atraso, a parada automática começa desligada para você decidir.")
                .font(.footnote)
                .foregroundStyle(.secondary)
        }
    }

    private func field(_ title: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title)
                .font(.caption)
                .foregroundStyle(.secondary)
            TextField(title, text: text)
                .keyboardType(.decimalPad)
                .textFieldStyle(.roundedBorder)
        }
    }

    private func estimateCard(_ status: TelemetrySnapshot) -> some View {
        let estimate = model.estimate(for: status)
        return Card {
            Text("Previsão para \(Int(model.targetSocPercent))%")
                .font(.headline)
            TitleValue(title: "Energia necessária", value: String(format: "%.1f kWh", estimate.energyNeededKwh))
            TitleValue(title: "Tempo estimado", value: ChargingCalculator.formattedMinutes(estimate.timeMinutes))
            TitleValue(title: "Taxa de ativação", value: ChargingCalculator.formattedReais(max(parse(model.activationFeeText), 0)))
            TitleValue(title: "Energia", value: ChargingCalculator.formattedReais(estimate.energyCost))
            TitleValue(title: "Total previsto", value: ChargingCalculator.formattedReais(estimate.totalCost))
            Text("Ociosidade: \(ChargingCalculator.formattedReais(estimate.idleCostPerMinute)) por minuto após \(model.graceMinutesText) min de carência.")
                .font(.footnote)
                .foregroundStyle(.secondary)
        }
    }

    private func actionsCard(_ status: TelemetrySnapshot) -> some View {
        Card {
            Button {
                Task { await model.saveChargingPlan() }
            } label: {
                Label("Aplicar plano e tarifas", systemImage: "checkmark.circle.fill")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .disabled(model.isSending)
            if status.mode == .charging {
                Button(role: .destructive) {
                    confirmStop = true
                } label: {
                    Label("Parar carregamento", systemImage: "stop.fill")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.bordered)
            }
            if model.activePlan != nil {
                Button {
                    Task { await model.finishActivePlan() }
                } label: {
                    Label("Finalizar plano no histórico", systemImage: "flag.checkered")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.bordered)
            }
        }
    }

    private func priceReportCard(_ status: TelemetrySnapshot) -> some View {
        let estimate = model.estimate(for: status)
        let text = """
        Recarga em \(Date().formatted(date: .numeric, time: .shortened)): \
        \(Formatting.value(status.evSocPercent, digits: 1, suffix: "%")) → meta \(Int(model.targetSocPercent))%, \
        potência \(Formatting.value(status.chargingPowerKw, digits: 1, suffix: " kW")), \
        taxa de ativação \(ChargingCalculator.formattedReais(parse(model.activationFeeText))), \
        \(ChargingCalculator.formattedReais(parse(model.pricePerKwhText)))/kWh, \
        ociosidade \(ChargingCalculator.formattedReais(parse(model.idlePriceText)))/min após \(model.graceMinutesText) min, \
        total previsto \(ChargingCalculator.formattedReais(estimate.totalCost)).
        """
        return Card {
            Text("Reportar tarifa")
                .font(.headline)
            Text("Não há API pública de escrita no Open Charge Map para tarifas. Compartilhe ou copie o resumo e edite o posto no site do OCM ou do PlugShare.")
                .font(.footnote)
                .foregroundStyle(.secondary)
            ShareLink(item: text) {
                Label("Compartilhar resumo da tarifa", systemImage: "square.and.arrow.up")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.bordered)
            Link(destination: URL(string: "https://map.openchargemap.io")!) {
                Label("Abrir Open Charge Map", systemImage: "map")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.bordered)
            Link(destination: URL(string: "https://www.plugshare.com")!) {
                Label("Abrir PlugShare", systemImage: "ev.charger")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.bordered)
        }
    }

    private var historySection: some View {
        Group {
            if !model.planHistory.isEmpty {
                SectionTitle(title: "Histórico de recargas")
                ForEach(model.planHistory.filter { $0.endedAt != nil }) { plan in
                    Card {
                        HStack {
                            Text(Formatting.date(plan.startedAt))
                                .font(.subheadline.bold())
                            Spacer()
                            if let total = plan.totalCost {
                                Text(ChargingCalculator.formattedReais(total))
                                    .fontWeight(.semibold)
                            }
                        }
                        Text("\(Formatting.value(plan.startSocPercent, digits: 0, suffix: "%")) → \(Formatting.value(plan.finalSocPercent, digits: 0, suffix: "%")) · \(Formatting.value(plan.energyKwh, digits: 1, suffix: " kWh")) · \(plan.chargerType == "fast" ? "rápida" : "lenta")")
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                    }
                }
            }
        }
    }

    private func parse(_ text: String) -> Double {
        Double(text.replacingOccurrences(of: ",", with: ".").trimmingCharacters(in: .whitespacesAndNewlines)) ?? 0
    }
}
