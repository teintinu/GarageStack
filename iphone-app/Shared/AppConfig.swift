import Foundation

/// Valores compilados no app. O token de dispositivo e o MESMO configurado no GarageStack
/// (MOBILE_DEVICE_TOKEN). Trocar o token exige gerar o projeto e reinstalar o app.
enum AppConfig {
    static let baseURL = URL(string: "https://fumaresia.teintinu.com")!
    static let deviceToken = "gsd_REPLACE_WITH_MOBILE_DEVICE_TOKEN"
    static let vehicleName = "Fumaresia"
    static let usableBatteryKwh = 53.9
}
