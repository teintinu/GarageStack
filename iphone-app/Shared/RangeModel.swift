import Foundation

/// Estimativa de autonomia em velocidade constante. Usa a geometria do MG4 Urban 54 kWh
/// (Cd 0.27, área frontal 2.26 m², massa com motorista 1.584 kg, resistência de rolamento 0.011)
/// e um fator de calibração extraído do consumo real dos últimos dias no GarageStack.
struct RangeEstimate: Identifiable, Sendable {
    let speedKmh: Double
    let consumptionKwhPer100Km: Double
    let rangeKm: Double
    var id: Double { speedKmh }
}

struct RangeModel: Sendable {
    static let usableKwh = 53.9
    static let dragCoefficient = 0.27
    static let frontalAreaM2 = 2.26
    static let massKg = 1504 + 80
    static let rollingResistance = 0.011
    static let drivetrainEfficiency = 0.86
    static let airDensity = 1.2
    static let gravity = 9.81

    static let speeds: [Double] = [70, 80, 90, 100, 110, 120]

    /// Consumo em kWh/100 km numa velocidade constante, incluindo perdas e carga auxiliar.
    static func consumptionPer100Km(speedKmh: Double, auxKw: Double, calibration: Double = 1) -> Double {
        let v = max(speedKmh / 3.6, 0.1)
        let aeroWatts = 0.5 * airDensity * dragCoefficient * frontalAreaM2 * pow(v, 3)
        let rollingWatts = rollingResistance * Double(massKg) * gravity * v
        let batteryWatts = (aeroWatts + rollingWatts) / drivetrainEfficiency + max(auxKw, 0) * 1000
        let kwhPerKm = batteryWatts / 1000 / v
        return kwhPerKm * 100 * max(calibration, 0.2)
    }

    static func estimates(socPercent: Double, auxKw: Double, calibration: Double) -> [RangeEstimate] {
        let usableRemaining = usableKwh * max(0, min(socPercent, 100)) / 100
        return speeds.map { speed in
            let consumption = consumptionPer100Km(speedKmh: speed, auxKw: auxKw, calibration: calibration)
            let range = consumption > 0 ? usableRemaining / consumption * 100 : 0
            return RangeEstimate(speedKmh: speed, consumptionKwhPer100Km: consumption, rangeKm: range)
        }
    }

    /// Calibra o modelo com o consumo diário real. Devolve o fator, a média histórica e quantos
    /// dias válidos entraram. Sem histórico, o fator é 1.
    static func calibration(stats: [DailyStatDto], auxKw: Double) -> (factor: Double, average: Double?, days: Int) {
        var energy = 0.0
        var distance = 0.0
        var days = 0
        for day in stats {
            guard let d = day.distanceKm, let e = day.counterTotal, d > 5, e > 0 else { continue }
            energy += e
            distance += d
            days += 1
        }
        guard distance > 0, days >= 2 else { return (1, nil, days) }
        let average = energy / distance * 100
        // O uso misto da cidade e estrada é comparado com uma velocidade de referência de 80 km/h.
        let reference = consumptionPer100Km(speedKmh: 80, auxKw: auxKw, calibration: 1)
        let raw = average / max(reference, 0.1)
        return (min(max(raw, 0.65), 1.7), average, days)
    }
}
