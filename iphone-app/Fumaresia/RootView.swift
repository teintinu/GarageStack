import SwiftUI

struct RootView: View {
    @EnvironmentObject private var model: AppModel

    var body: some View {
        TabView {
            CarModeView()
                .tabItem { Label("Carro", systemImage: "car.fill") }
            ChargingView()
                .tabItem { Label("Recarga", systemImage: "bolt.car.fill") }
            RangeView()
                .tabItem { Label("Autonomia", systemImage: "speedometer") }
            CareView()
                .tabItem { Label("Cuidados", systemImage: "wrench.and.screwdriver.fill") }
        }
    }
}
