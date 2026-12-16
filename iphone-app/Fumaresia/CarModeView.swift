import SwiftUI

struct CarModeView: View {
    @EnvironmentObject private var model: AppModel
    @State private var confirmStopCharging = false

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 12) {
                    if let message = model.actionMessage {
                        Text(message)
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    if let error = model.errorMessage {
                        Label(error, systemImage: "exclamationmark.triangle.fill")
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }
                    if let status = model.status {
                        modeCard(status)
                        alertsSection
                        switch status.mode {
                        case .driving:
                            drivingSection(status)
                        case .charging:
                            chargingSection(status)
                        case .parked, .parkedConnected:
                            parkedSection(status)
                        }
                    } else {
                        ProgressView("Lendo o estado do carro...")
                            .padding(.top, 60)
                    }
                }
                .padding()
            }
            .navigationTitle(AppConfig.vehicleName)
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button {
                        Task { await model.refreshCar() }
                    } label: {
                        Label("Atualizar carro", systemImage: "arrow.clockwise")
                    }
                    .disabled(model.isSending)
                }
            }
            .confirmationDialog("Parar o carregamento agora?", isPresented: $confirmStopCharging, titleVisibility: .visible) {
                Button("Parar carregamento", role: .destructive) {
                    Task { await model.stopCharging() }
                }
                Button("Cancelar", role: .cancel) {}
            }
        }
    }

    private func modeCard(_ status: TelemetrySnapshot) -> some View {
        Card {
            HStack(alignment: .firstTextBaseline) {
                Label(status.mode.title, systemImage: status.mode.symbol)
                    .font(.title2.bold())
                Spacer()
                Text(Formatting.value(status.evSocPercent, suffix: "%"))
                    .font(.title.bold())
            }
            ProgressView(value: min(max((status.evSocPercent ?? 0) / 100, 0), 1))
                .tint(.green)
            HStack {
                Text("Autonomia: \(Formatting.value(status.electricRangeKm, suffix: " km"))")
                Spacer()
                if let updated = model.lastUpdated {
                    Text(updated.formatted(date: .omitted, time: .shortened))
                }
            }
            .font(.footnote)
            .foregroundStyle(.secondary)
            TitleValue(title: "Bateria 12 V", value: Formatting.value(status.batteryVoltage, digits: 1, suffix: " V"))
            TitleValue(title: "Temperatura interna", value: Formatting.value(status.interiorTemperature, digits: 1, suffix: " °C"))
            TitleValue(title: "Temperatura externa", value: Formatting.value(status.exteriorTemperature, digits: 1, suffix: " °C"))
            TitleValue(title: "Odômetro", value: Formatting.value(status.odometerKm, digits: 0, suffix: " km"))
        }
    }

    private var alertsSection: some View {
        Group {
            if !model.alerts.isEmpty {
                SectionTitle(title: "Alertas")
                ForEach(model.alerts) { alert in
                    alertCard(alert)
                }
            }
        }
    }

    private func alertCard(_ alert: SafetyAlertDto) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(alert.title)
                        .font(.headline)
                    Text(alert.message)
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                if alert.autoAction {
                    TimelineView(.periodic(from: .now, by: 1)) { _ in
                        Text("\(model.secondsLeft(for: alert) ?? 0)s")
                            .font(.title2.bold())
                            .foregroundStyle(.red)
                            .monospacedDigit()
                    }
                }
            }
            HStack(spacing: 10) {
                switch alert.kind {
                case "heating":
                    Button("Desligar agora") {
                        Task {
                            await model.cancelAlert(alert)
                            await model.turnOffHeating()
                        }
                    }
                    .buttonStyle(.borderedProminent)
                    Button("Manter ligado") {
                        Task { await model.cancelAlert(alert) }
                    }
                    .buttonStyle(.bordered)
                case "unlocked":
                    Button("Trancar agora") {
                        Task { await model.lockNow() }
                    }
                    .buttonStyle(.borderedProminent)
                    Button("Manter destrancado") {
                        Task { await model.cancelAlert(alert) }
                    }
                    .buttonStyle(.bordered)
                default:
                    Button("Ok") {
                        Task { await model.cancelAlert(alert) }
                    }
                    .buttonStyle(.bordered)
                }
                Spacer()
            }
        }
        .padding()
        .background(Color.red.opacity(0.12))
        .clipShape(RoundedRectangle(cornerRadius: 14))
    }

    private func drivingSection(_ status: TelemetrySnapshot) -> some View {
        Group {
            SectionTitle(title: "Dirigindo")
            Card {
                TitleValue(title: "Velocidade", value: Formatting.value(status.speed, digits: 0, suffix: " km/h"))
                TitleValue(title: "Farol baixo", value: status.lightsDippedBeam == true ? "ligado" : "apagado")
                TitleValue(title: "Farol alto", value: status.lightsMainBeam == true ? "ligado" : "apagado")
                TitleValue(title: "Lanternas", value: status.lightsSide == true ? "ligadas" : "apagadas")
                if status.lightsDippedBeam == false {
                    Label("Ligue o farol baixo: é obrigatório em rodovia e evita multa.", systemImage: "lightbulb.fill")
                        .font(.footnote)
                        .foregroundStyle(.orange)
                }
            }
            SectionTitle(title: "Autonomia estimada por velocidade")
            let estimates = model.rangeEstimates(for: status)
            Card {
                ForEach(estimates) { estimate in
                    HStack {
                        Text("\(Int(estimate.speedKmh)) km/h")
                            .fontWeight(.semibold)
                        Spacer()
                        Text(Formatting.value(estimate.rangeKm, suffix: " km"))
                        Text("· \(Formatting.value(estimate.consumptionKwhPer100Km, digits: 1, suffix: " kWh/100"))")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                    .font(.subheadline)
                }
            }
        }
    }

    private func chargingSection(_ status: TelemetrySnapshot) -> some View {
        let estimate = model.estimate(for: status)
        return Group {
            SectionTitle(title: "Carregando")
            Card {
                ProgressView(value: min(max((status.evSocPercent ?? 0) / 100, 0), 1))
                    .tint(.green)
                TitleValue(title: "Potência", value: Formatting.value(status.chargingPowerKw, digits: 1, suffix: " kW"))
                TitleValue(title: "Meta", value: "\(Int(model.targetSocPercent))%")
                TitleValue(title: "Tempo estimado", value: ChargingCalculator.formattedMinutes(estimate.timeMinutes))
                TitleValue(title: "Custo estimado", value: ChargingCalculator.formattedReais(estimate.totalCost))
                TitleValue(title: "Parada automática ao atingir a meta", value: model.autoStop ? "ligada" : "desligada")
                Button(role: .destructive) {
                    confirmStopCharging = true
                } label: {
                    Label("Parar carregamento", systemImage: "stop.fill")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
            }
            Text("Ajuste tarifas, meta e parada automática na aba Recarga.")
                .font(.footnote)
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func parkedSection(_ status: TelemetrySnapshot) -> some View {
        Group {
            SectionTitle(title: status.mode.title)
            Card {
                TitleValue(title: "Trancamento", value: status.isLocked == true ? "trancado" : (status.isLocked == false ? "DESTRANCADO" : "sem dados"))
                TitleValue(title: "Motor", value: status.engineRunning == true ? "ligado" : "desligado")
                TitleValue(title: "Conectado ao carregador", value: status.chargerConnected == true ? "sim" : "não")
                TitleValue(title: "Aquecimento de banco/volante", value: status.seatHeatingOn ? "ligado" : "desligado")
                if status.isLocked == false {
                    Button {
                        Task { await model.lockNow() }
                    } label: {
                        Label("Trancar agora", systemImage: "lock.fill")
                            .frame(maxWidth: .infinity)
                    }
                    .buttonStyle(.borderedProminent)
                }
                Button {
                    Task { await model.refreshCar() }
                } label: {
                    Label("Atualizar estado do carro", systemImage: "arrow.clockwise")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.bordered)
                .disabled(model.isSending)
            }
            tyreCard(status)
        }
    }

    private func tyreCard(_ status: TelemetrySnapshot) -> some View {
        Card {
            Text("Pressão dos pneus (recomendado: 2,5 bar a frio)")
                .font(.subheadline.bold())
            TitleValue(title: "Dianteiro esquerdo", value: pressure(status.tyrePressureFrontLeft))
            TitleValue(title: "Dianteiro direito", value: pressure(status.tyrePressureFrontRight))
            TitleValue(title: "Traseiro esquerdo", value: pressure(status.tyrePressureRearLeft))
            TitleValue(title: "Traseiro direito", value: pressure(status.tyrePressureRearRight))
        }
    }

    private func pressure(_ value: Double?) -> String {
        guard let value else { return "sem dados" }
        let within = abs(value - 2.5) <= 0.15
        return String(format: "%.2f bar", value) + (within ? " ✓" : " ⚠")
    }
}
