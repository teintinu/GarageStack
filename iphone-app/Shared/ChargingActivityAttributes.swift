import ActivityKit
import Foundation

struct ChargingActivityAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        var socPercent: Double
        var targetSocPercent: Double
        var powerKw: Double
        var minutesRemaining: Double
        var totalCost: Double
        var isCharging: Bool
        var autoStop: Bool
        var updatedAt: Date
    }

    var vehicleName: String
}
