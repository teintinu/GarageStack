import SwiftUI

struct RangeView: View {
    @EnvironmentObject private var model: AppModel

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 12) {
                    if let status = model.status {
                        let calibration = model.rangeCalibration(for: status)
                        let estimates = model.rangeEstimates(for: status)
                        Card {
                            Text("Estimativa de autonomia")
                                .font(.headline)
                            TitleValue(title: "Carga atual", value: Formatting.value(status.evSocPercent, digits: 1, suffix: "%"))
                            TitleValue(title: "Bateria utilizável", value: "53,9 kWh")
                            TitleValue(title: "Consumo histórico (90 dias)", value: calibration.average.map { String(format: "%.1f kWh/100 km", $0) } ?? "sem histórico suficiente")
                            TitleValue(title: "Dias no histórico", value: "\(calibration.days)")
                            TitleValue(title: "Fator de calibração", value: String(format: "%.2f", calibration.factor))
                            Text("Modelo físico: Cd 0,27, área frontal 2,26 m², massa 1.584 kg com motorista, rolamento 0,011, eficiência 0,86 e carga auxiliar \(String(format: "%.2f", model.auxPowerKw(for: status))) kW. O consumo real dos últimos 90 dias calibra o resultado.")
                                .font(.footnote)
                                .foregroundStyle(.secondary)
                        }
                        Card {
                            HStack {
                                Text("Velocidade")
                                Spacer()
                                Text("Consumo")
                                Spacer()
                                Text("Autonomia")
                            }
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            ForEach(estimates) { estimate in
                                HStack {
                                    Text("\(Int(estimate.speedKmh)) km/h").fontWeight(.semibold)
                                    Spacer()
                                    Text(String(format: "%.1f kWh/100", estimate.consumptionKwhPer100Km))
                                    Spacer()
                                    Text(String(format: "%.0f km", estimate.rangeKm)).fontWeight(.semibold)
                                }
                                .font(.subheadline)
                            }
                        }
                        if let range = status.electricRangeKm {
                            Text("Autonomia indicada pelo carro: \(Formatting.value(range, suffix: " km")) (pode usar um ciclo diferente).")
                                .font(.footnote)
                                .foregroundStyle(.secondary)
                                .frame(maxWidth: .infinity, alignment: .leading)
                        }
                    } else {
                        ProgressView("Lendo o estado do carro...")
                            .padding(.top, 60)
                    }
                }
                .padding()
            }
            .navigationTitle("Autonomia")
        }
    }
}
