import ActivityKit
import SwiftUI
import WidgetKit

struct ChargingLiveActivityWidget: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: ChargingActivityAttributes.self) { context in
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Image(systemName: "bolt.car.fill")
                    Text(context.attributes.vehicleName)
                        .font(.headline)
                    Spacer()
                    Text("\(Int(context.state.socPercent.rounded()))%")
                        .font(.title2.bold())
                }
                ProgressView(value: min(max(context.state.socPercent / 100, 0), 1))
                    .tint(.green)
                HStack {
                    Text("Meta \(Int(context.state.targetSocPercent.rounded()))%")
                    Spacer()
                    if context.state.minutesRemaining > 0 {
                        Text("\(Int(context.state.minutesRemaining.rounded())) min")
                    }
                    Text(String(format: "R$ %.2f", context.state.totalCost))
                }
                .font(.caption)
                .foregroundStyle(.secondary)
                Button(intent: StopChargingIntent()) {
                    Label("Parar carregamento", systemImage: "stop.fill")
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .tint(.red)
            }
            .padding()
            .activityBackgroundTint(Color.black.opacity(0.85))
            .activitySystemActionForegroundColor(.white)
        } dynamicIsland: { context in
            DynamicIsland {
                DynamicIslandExpandedRegion(.leading) {
                    Label(context.attributes.vehicleName, systemImage: "bolt.car.fill")
                }
                DynamicIslandExpandedRegion(.trailing) {
                    Text("\(Int(context.state.socPercent.rounded()))%")
                        .font(.headline)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    VStack(spacing: 6) {
                        ProgressView(value: min(max(context.state.socPercent / 100, 0), 1))
                            .tint(.green)
                        Button(intent: StopChargingIntent()) {
                            Label("Parar", systemImage: "stop.fill")
                        }
                        .buttonStyle(.borderedProminent)
                        .tint(.red)
                    }
                }
            } compactLeading: {
                Image(systemName: "bolt.car.fill")
            } compactTrailing: {
                Text("\(Int(context.state.socPercent.rounded()))%")
            } minimal: {
                Image(systemName: "bolt.car.fill")
            }
        }
    }
}
