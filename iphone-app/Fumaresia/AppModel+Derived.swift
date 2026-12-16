import Foundation

extension AppModel {
    func auxPowerKw(for snapshot: TelemetrySnapshot?) -> Double {
        var power = 0.45
        if snapshot?.climateOn == true { power += 0.5 }
        if let exterior = snapshot?.exteriorTemperature, exterior > 30 { power += 0.2 }
        return power
    }

    func rangeCalibration(for snapshot: TelemetrySnapshot?) -> (factor: Double, average: Double?, days: Int) {
        RangeModel.calibration(stats: dailyStats, auxKw: auxPowerKw(for: snapshot))
    }

    func rangeEstimates(for snapshot: TelemetrySnapshot) -> [RangeEstimate] {
        let calibration = rangeCalibration(for: snapshot)
        return RangeModel.estimates(
            socPercent: snapshot.evSocPercent ?? 0,
            auxKw: auxPowerKw(for: snapshot),
            calibration: calibration.factor)
    }

    func formattedLastUpdate() -> String {
        guard let lastUpdated else { return "aguardando" }
        return lastUpdated.formatted(date: .omitted, time: .shortened)
    }
}
