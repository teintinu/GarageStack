import Foundation

struct VehicleDto: Codable, Identifiable, Sendable {
    let id: Int
    let vin: String
    let model: String?
    let series: String?
    let vehicleType: String?
    let hvBatteryCapacityKwh: Double?
    let seatHeatingMaxLevel: Int?
    let hasSteeringWheelHeating: Bool?
    let supportsTargetSoc: Bool?
}

struct TelemetrySnapshot: Codable, Sendable {
    let recordedAt: String?
    let isLocked: Bool?
    let engineRunning: Bool?
    let climateOn: Bool?
    let speed: Double?
    let batteryVoltage: Double?
    let interiorTemperature: Double?
    let exteriorTemperature: Double?
    let evSocPercent: Double?
    let electricRangeKm: Double?
    let isCharging: Bool?
    let chargerConnected: Bool?
    let tyrePressureFrontLeft: Double?
    let tyrePressureFrontRight: Double?
    let tyrePressureRearLeft: Double?
    let tyrePressureRearRight: Double?
    let hvPower: Double?
    let hvSocKwh: Double?
    let hvTotalCapacityKwh: Double?
    let lightsMainBeam: Bool?
    let lightsDippedBeam: Bool?
    let lightsSide: Bool?
    let heatedSeatFrontLeft: Int?
    let heatedSeatFrontRight: Int?
    let steeringWheelHeating: Bool?
    let remainingChargingTime: Int?
    let chargingType: String?
    let chargingLastStartAt: String?
    let chargingLastEndAt: String?
    let obcCurrent: Double?
    let obcVoltage: Double?
    let obcPowerSinglePhase: Double?
    let obcPowerThreePhase: Double?
    let mileageSinceLastCharge: Double?
    let odometerKm: Double?
    let socTargetPercent: Int?
}

struct DailyStatDto: Codable, Sendable {
    let date: String
    let evSocPercent: Double?
    let tyrePressureFrontLeft: Double?
    let tyrePressureFrontRight: Double?
    let tyrePressureRearLeft: Double?
    let tyrePressureRearRight: Double?
    let batteryVoltageLow: Double?
    let counterTotal: Double?
    let sinceChargeTotal: Double?
    let distanceKm: Double?
    let exteriorTemperature: Double?
}

struct SafetyAlertDto: Codable, Identifiable, Sendable {
    let id: String
    let kind: String
    let title: String
    let message: String
    let autoAction: Bool
    let createdAt: String?
    let deadlineAt: String?
    let secondsLeft: Double?
}

struct ChargingPlanDto: Codable, Identifiable, Sendable {
    let id: Int
    let startedAt: String?
    let chargingStartedAt: String?
    let endedAt: String?
    let startSocPercent: Double
    let targetSocPercent: Double
    let autoStop: Bool
    let chargerType: String
    let startPowerKw: Double
    let activationFee: Double
    let pricePerKwh: Double
    let idlePricePerMinute: Double
    let idleGraceMinutes: Int
    let finalSocPercent: Double?
    let energyKwh: Double?
    let totalCost: Double?
    let targetReached: Bool
    let stopReason: String?
}

struct ChargingPlanRequest: Codable, Sendable {
    let targetSocPercent: Double
    let autoStop: Bool
    let chargerType: String
    let activationFee: Double
    let pricePerKwh: Double
    let idlePricePerMinute: Double
    let idleGraceMinutes: Int
    let startPowerKw: Double
}

struct MaintenanceItemDto: Codable, Identifiable, Sendable {
    let id: Int
    let vehicleId: Int
    let name: String
    let notes: String?
    let intervalKm: Double?
    let intervalMonths: Int?
    let lastServiceDate: String?
    let lastServiceOdometerKm: Double?
    let dueStatus: String
    let nextDueDate: String?
    let nextDueOdometerKm: Double?
    let daysRemaining: Int?
    let kmRemaining: Double?
}

struct CommandRequest: Codable, Sendable {
    let value: String
}

enum DriveMode: String, Sendable {
    case driving, charging, parkedConnected, parked

    var title: String {
        switch self {
        case .driving: return "Dirigindo"
        case .charging: return "Carregando"
        case .parkedConnected: return "Parado, conectado"
        case .parked: return "Parado"
        }
    }

    var symbol: String {
        switch self {
        case .driving: return "car.fill"
        case .charging: return "bolt.car.fill"
        case .parkedConnected: return "powerplug.fill"
        case .parked: return "parkingsign.circle.fill"
        }
    }
}

extension TelemetrySnapshot {
    var mode: DriveMode {
        if isCharging == true { return .charging }
        if engineRunning == true || (speed ?? 0) > 5 { return .driving }
        if chargerConnected == true { return .parkedConnected }
        return .parked
    }

    /// Potência de recarga em kW. O gateway publica o carregador de bordo em kW desde a versão
    /// que o Worker normaliza; potências pequenas ou ausentes caem para a potência HV.
    var chargingPowerKw: Double {
        let three = obcPowerThreePhase ?? 0
        let single = obcPowerSinglePhase ?? 0
        let obc = max(three, single)
        if obc > 0.05 { return obc }
        let hv = abs(hvPower ?? 0)
        return hv > 0.05 ? hv : 0
    }

    var seatHeatingOn: Bool {
        (heatedSeatFrontLeft ?? 0) > 0 || (heatedSeatFrontRight ?? 0) > 0 || steeringWheelHeating == true
    }

    var hasAnyTyreReading: Bool {
        tyrePressureFrontLeft != nil || tyrePressureFrontRight != nil
            || tyrePressureRearLeft != nil || tyrePressureRearRight != nil
    }
}
