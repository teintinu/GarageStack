import ActivityKit
import AppIntents
import Foundation

/// Botão da Live Activity: manda parar o carregamento direto ao GarageStack, sem abrir o app.
struct StopChargingIntent: AppIntent {
    static var title: LocalizedStringResource = "Parar carregamento"
    static var description = IntentDescription("Envia o comando para parar o carregamento do carro.")

    func perform() async throws -> some IntentResult {
        let vehiclesURL = AppConfig.baseURL.appendingPathComponent("api/vehicles")
        var request = URLRequest(url: vehiclesURL)
        request.setValue("Bearer \(AppConfig.deviceToken)", forHTTPHeaderField: "Authorization")
        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) else {
            throw DeviceCommandError.failed
        }
        let vehicles = try JSONDecoder().decode([VehicleDto].self, from: data)
        guard let vehicle = vehicles.first else { throw DeviceCommandError.failed }

        let commandURL = AppConfig.baseURL.appendingPathComponent("api/vehicles/\(vehicle.vin)/commands/charging")
        var commandRequest = URLRequest(url: commandURL)
        commandRequest.httpMethod = "POST"
        commandRequest.setValue("Bearer \(AppConfig.deviceToken)", forHTTPHeaderField: "Authorization")
        commandRequest.setValue("application/json", forHTTPHeaderField: "Content-Type")
        commandRequest.httpBody = try JSONEncoder().encode(CommandRequest(value: "false"))
        let (_, commandResponse) = try await URLSession.shared.data(for: commandRequest)
        guard let commandHttp = commandResponse as? HTTPURLResponse, (200..<300).contains(commandHttp.statusCode) else {
            throw DeviceCommandError.failed
        }

        for activity in Activity<ChargingActivityAttributes>.activities {
            await activity.end(nil, dismissalPolicy: .immediate)
        }
        return .result()
    }
}

enum DeviceCommandError: Error {
    case failed
}
