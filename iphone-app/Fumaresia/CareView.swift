import SwiftUI

struct CareView: View {
    @EnvironmentObject private var model: AppModel

    private let manualTips: [(String, String)] = [
        ("Pneus", "Confira a pressão a frio pelo menos uma vez por mês: 2,5 bar / 37 psi em todas as rodas. Inspecione danos e o desgaste."),
        ("Bateria de alta tensão", "Prefira carga lenta. Faça uma carga lenta até 100% para equalização pelo menos uma vez por mês."),
        ("Carga rápida", "Use carga rápida em viagens e emergências. Acima de 80% em carga rápida o app avisa."),
        ("Carro parado", "Se for ficar parado, não deixe mais de 7 dias com carga baixa e carregue ao menos a cada 3 meses mantendo acima de 50%."),
        ("Bateria de 12 V", "Use o carro ou mantenha ligado mais de meia hora por semana. Parado por mais de um mês, desconecte o terminal negativo."),
        ("Revisões", "Revisão a cada 24.000 km ou 12 meses, o que ocorrer primeiro (tolerância de 1.000 km ou 1 mês)."),
        ("Fluidos", "Fluido de freio a cada 2 anos ou 48.000 km. Fluido da transmissão e arrefecimento a cada 4 anos ou 96.000 km."),
        ("Aquecimento", "Banco ou volante aquecido com temperatura interna acima de 25 °C é desligado automaticamente em 30 segundos pelo servidor, salvo se você cancelar."),
        ("Segurança", "O carro destrancado e parado é trancado automaticamente em 30 segundos, salvo se você cancelar."),
        ("Farol", "Dirija com o farol baixo aceso. O app alerta quando o farol baixo estiver apagado em movimento.")
    ]

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(spacing: 12) {
                    if let status = model.status {
                        vehicleCheckCard(status)
                    }
                    SectionTitle(title: "Manutenções do GarageStack")
                    if model.maintenance.isEmpty {
                        Text("Nenhum item de manutenção encontrado. Use o contrato de manutenção para criar os itens do manual.")
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    } else {
                        ForEach(model.maintenance) { item in
                            maintenanceCard(item)
                        }
                    }
                    SectionTitle(title: "Cuidados do manual da MG4 Urban")
                    ForEach(manualTips, id: \.0) { tip in
                        Card {
                            Text(tip.0)
                                .font(.subheadline.bold())
                            Text(tip.1)
                                .font(.footnote)
                                .foregroundStyle(.secondary)
                        }
                    }
                }
                .padding()
            }
            .navigationTitle("Cuidados")
        }
    }

    private func vehicleCheckCard(_ status: TelemetrySnapshot) -> some View {
        Card {
            Text("Verificação rápida")
                .font(.headline)
            TitleValue(title: "Pressão dianteira esquerda", value: pressure(status.tyrePressureFrontLeft))
            TitleValue(title: "Pressão dianteira direita", value: pressure(status.tyrePressureFrontRight))
            TitleValue(title: "Pressão traseira esquerda", value: pressure(status.tyrePressureRearLeft))
            TitleValue(title: "Pressão traseira direita", value: pressure(status.tyrePressureRearRight))
            TitleValue(title: "Bateria 12 V", value: Formatting.value(status.batteryVoltage, digits: 1, suffix: " V"))
            TitleValue(title: "Odômetro", value: Formatting.value(status.odometerKm, digits: 0, suffix: " km"))
            if let low = status.batteryVoltage, low < 12.0 {
                Label("Bateria de 12 V baixa: use o carro para recarregar.", systemImage: "battery.25")
                    .font(.footnote)
                    .foregroundStyle(.orange)
            }
        }
    }

    private func maintenanceCard(_ item: MaintenanceItemDto) -> some View {
        let color: Color = switch item.dueStatus {
        case "overdue": .red
        case "dueSoon": .orange
        case "ok": .green
        default: .secondary
        }
        return Card {
            HStack {
                Text(item.name)
                    .font(.subheadline.bold())
                Spacer()
                Text(statusLabel(item.dueStatus))
                    .font(.caption.bold())
                    .foregroundStyle(color)
            }
            if let notes = item.notes, !notes.isEmpty {
                Text(notes)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
            HStack(spacing: 12) {
                if let km = item.kmRemaining {
                    Text("\(Int(km.rounded())) km")
                }
                if let days = item.daysRemaining {
                    Text("\(days) dias")
                }
                if let next = item.nextDueOdometerKm {
                    Text("@ \(Int(next.rounded())) km")
                }
            }
            .font(.caption)
            .foregroundStyle(.secondary)
        }
    }

    private func statusLabel(_ status: String) -> String {
        switch status {
        case "overdue": return "ATRASADO"
        case "dueSoon": return "PRÓXIMO"
        case "ok": return "EM DIA"
        default: return "SEM DADOS"
        }
    }

    private func pressure(_ value: Double?) -> String {
        guard let value else { return "sem dados" }
        let within = abs(value - 2.5) <= 0.15
        return String(format: "%.2f bar", value) + (within ? " ✓" : " ⚠")
    }
}
