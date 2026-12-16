import Foundation

struct ChargingInputs: Sendable {
    var activationFee: Double
    var pricePerKwh: Double
    var idlePricePerMinute: Double
    var graceMinutes: Int
    var targetSocPercent: Double
    var powerKw: Double
    var usableBatteryKwh: Double = 53.9
}

struct ChargingEstimate: Sendable {
    let energyNeededKwh: Double
    let timeMinutes: Double
    let energyCost: Double
    let totalCost: Double
    let idleCostPerMinute: Double
}

enum ChargingCalculator {
    static func estimate(currentSocPercent: Double, inputs: ChargingInputs) -> ChargingEstimate {
        let current = max(0, min(currentSocPercent, 100))
        let target = max(current, min(inputs.targetSocPercent, 100))
        let energy = (target - current) / 100 * max(inputs.usableBatteryKwh, 1)
        let power = max(inputs.powerKw, 0.1)
        let minutes = energy / power * 60
        let energyCost = energy * max(inputs.pricePerKwh, 0)
        let total = max(inputs.activationFee, 0) + energyCost
        return ChargingEstimate(
            energyNeededKwh: energy,
            timeMinutes: minutes,
            energyCost: energyCost,
            totalCost: total,
            idleCostPerMinute: max(inputs.idlePricePerMinute, 0))
    }

    static func formattedReais(_ value: Double) -> String {
        let formatter = NumberFormatter()
        formatter.locale = Locale(identifier: "pt_BR")
        formatter.numberStyle = .currency
        formatter.currencyCode = "BRL"
        return formatter.string(from: NSNumber(value: value)) ?? String(format: "R$ %.2f", value)
    }

    static func formattedMinutes(_ minutes: Double) -> String {
        guard minutes.isFinite, minutes > 0 else { return "0 min" }
        let total = Int(minutes.rounded())
        let hours = total / 60
        let mins = total % 60
        return hours > 0 ? "\(hours) h \(mins) min" : "\(mins) min"
    }
}

enum ChargingDefaults {
    static let slowMaxKw = 11.0

    static func chargerType(powerKw: Double) -> String {
        powerKw > slowMaxKw ? "fast" : "slow"
    }

    static func targetSoc(chargerType: String) -> Double {
        chargerType == "fast" ? 80 : 100
    }

    /// Carga lenta até 100% é a equalização recomendada pelo manual, pelo menos uma vez por mês.
    static func needsEqualization(history: [ChargingPlanDto], now: Date = Date()) -> Bool {
        let completedSlowFull = history.contains { plan in
            guard plan.chargerType == "slow", let finalSoc = plan.finalSocPercent, finalSoc >= 99 else { return false }
            guard let date = DateParsing.parse(plan.endedAt) else { return false }
            return now.timeIntervalSince(date) < 30 * 24 * 3600
        }
        return !completedSlowFull
    }
}
