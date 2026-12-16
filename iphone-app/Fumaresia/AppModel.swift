import ActivityKit
import Combine
import Foundation
import UserNotifications

@MainActor
final class AppModel: ObservableObject {
    let api = APIClient()

    @Published var vehicle: VehicleDto?
    @Published var status: TelemetrySnapshot?
    @Published var alerts: [SafetyAlertDto] = []
    @Published var maintenance: [MaintenanceItemDto] = []
    @Published var dailyStats: [DailyStatDto] = []
    @Published var activePlan: ChargingPlanDto?
    @Published var planHistory: [ChargingPlanDto] = []
    @Published var errorMessage: String?
    @Published var actionMessage: String?
    @Published var lastUpdated: Date?
    @Published var isSending = false

    @Published var activationFeeText: String = UserDefaults.standard.string(forKey: "activationFee") ?? "0" {
        didSet { UserDefaults.standard.set(activationFeeText, forKey: "activationFee") }
    }
    @Published var pricePerKwhText: String = UserDefaults.standard.string(forKey: "pricePerKwh") ?? "0" {
        didSet { UserDefaults.standard.set(pricePerKwhText, forKey: "pricePerKwh") }
    }
    @Published var idlePriceText: String = UserDefaults.standard.string(forKey: "idlePrice") ?? "0" {
        didSet { UserDefaults.standard.set(idlePriceText, forKey: "idlePrice") }
    }
    @Published var graceMinutesText: String = UserDefaults.standard.string(forKey: "graceMinutes") ?? "15" {
        didSet { UserDefaults.standard.set(graceMinutesText, forKey: "graceMinutes") }
    }
    @Published var powerOverrideText: String = UserDefaults.standard.string(forKey: "powerOverride") ?? "" {
        didSet { UserDefaults.standard.set(powerOverrideText, forKey: "powerOverride") }
    }
    @Published var targetSocPercent: Double = 80
    @Published var autoStop: Bool = true
    @Published var detectedChargerType: String?

    private var pollTask: Task<Void, Never>?
    private var pollCount = 0
    private var currentChargeKey: String?
    private var chargingDetectionStartedAt: Date?
    private var chargingPowerSamples: [Double] = []
    private var sessionPlanSaved = false
    private var loadedPlanID: Int?
    private var seenAlertIDs = Set<String>()
    private var lastLiveActivityUpdate = Date.distantPast

    var vin: String? { vehicle?.vin }

    func start() {
        guard pollTask == nil else { return }
        requestNotificationPermission()
        pollTask = Task { [weak self] in
            await self?.pollLoop()
        }
    }

    private func pollLoop() async {
        while !Task.isCancelled {
            await refreshOnce(includeSlow: pollCount % 20 == 0)
            pollCount += 1
            try? await Task.sleep(nanoseconds: 3_000_000_000)
        }
    }

    private func refreshOnce(includeSlow: Bool) async {
        do {
            if vehicle == nil {
                let vehicles: [VehicleDto] = try await api.get("/api/vehicles")
                vehicle = vehicles.first
            }
            guard let vin else { return }

            async let statusRequest: TelemetrySnapshot? = api.getOptional("/api/vehicles/\(vin)/status")
            async let alertsRequest: [SafetyAlertDto] = api.get("/api/vehicles/\(vin)/safety")
            let (newStatus, newAlerts) = try await (statusRequest, alertsRequest)
            status = newStatus
            alerts = newAlerts
            notifyNewAlerts(newAlerts)

            let plans: [ChargingPlanDto] = try await api.get(
                "/api/vehicles/\(vin)/charging-plans",
                query: [URLQueryItem(name: "limit", value: "20")])
            planHistory = plans
            activePlan = plans.first(where: { $0.endedAt == nil })

            if let newStatus {
                await updateChargingSession(with: newStatus)
            }
            if includeSlow {
                await loadSlowData(vin: vin)
            }
            await syncLiveActivity()
            lastUpdated = Date()
            errorMessage = nil
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    private func loadSlowData(vin: String) async {
        do {
            async let maintenanceRequest: [MaintenanceItemDto] = api.get("/api/vehicles/\(vin)/maintenance")
            let today = Date()
            let formatter = DateFormatter()
            formatter.calendar = Calendar(identifier: .gregorian)
            formatter.locale = Locale(identifier: "en_US_POSIX")
            formatter.dateFormat = "yyyy-MM-dd"
            let from = formatter.string(from: Calendar.current.date(byAdding: .day, value: -89, to: today) ?? today)
            let to = formatter.string(from: today)
            async let statsRequest: [DailyStatDto] = api.get(
                "/api/vehicles/\(vin)/stats/daily",
                query: [
                    URLQueryItem(name: "from", value: from),
                    URLQueryItem(name: "to", value: to),
                    URLQueryItem(name: "timeZone", value: TimeZone.current.identifier),
                ])
            let (items, stats) = try await (maintenanceRequest, statsRequest)
            maintenance = items
            dailyStats = stats
        } catch {
            // Mantém os dados anteriores; o erro principal aparece no refresh rápido.
        }
    }

    private func updateChargingSession(with snapshot: TelemetrySnapshot) async {
        guard snapshot.mode == .charging else {
            currentChargeKey = nil
            chargingDetectionStartedAt = nil
            chargingPowerSamples = []
            detectedChargerType = nil
            sessionPlanSaved = false
            loadedPlanID = nil
            return
        }

        let key = snapshot.chargingLastStartAt ?? "sem-inicio"
        if currentChargeKey != key {
            currentChargeKey = key
            chargingDetectionStartedAt = Date()
            chargingPowerSamples = []
            detectedChargerType = nil
            sessionPlanSaved = activePlan != nil
        }

        let power = snapshot.chargingPowerKw
        if power > 0.05 {
            chargingPowerSamples.append(power)
            if chargingPowerSamples.count > 20 { chargingPowerSamples.removeFirst() }
        }

        let elapsed = Date().timeIntervalSince(chargingDetectionStartedAt ?? Date())
        if detectedChargerType == nil, elapsed >= 20, let stable = stablePower() {
            let type = ChargingDefaults.chargerType(powerKw: stable)
            detectedChargerType = type
            if activePlan == nil && !sessionPlanSaved {
                targetSocPercent = ChargingDefaults.targetSoc(chargerType: type)
                autoStop = !(type == "slow" && ChargingDefaults.needsEqualization(history: planHistory))
                await saveChargingPlan()
            }
        }

        if let plan = activePlan, plan.id != loadedPlanID {
            loadedPlanID = plan.id
            targetSocPercent = plan.targetSocPercent
            autoStop = plan.autoStop
            activationFeeText = format(plan.activationFee)
            pricePerKwhText = format(plan.pricePerKwh)
            idlePriceText = format(plan.idlePricePerMinute)
            graceMinutesText = String(plan.idleGraceMinutes)
            if detectedChargerType == nil { detectedChargerType = plan.chargerType }
        }
    }

    private func stablePower() -> Double? {
        guard chargingPowerSamples.count >= 2 else { return chargingPowerSamples.last }
        let last = chargingPowerSamples.suffix(5)
        return last.reduce(0, +) / Double(last.count)
    }

    func currentPowerKw(for snapshot: TelemetrySnapshot) -> Double {
        if snapshot.chargingPowerKw > 0.05 { return snapshot.chargingPowerKw }
        if let value = parseNumber(powerOverrideText), value > 0.05 { return value }
        return detectedChargerType == "slow" ? 7.4 : 50
    }

    func currentInputs(for snapshot: TelemetrySnapshot) -> ChargingInputs {
        ChargingInputs(
            activationFee: parseNumber(activationFeeText) ?? 0,
            pricePerKwh: parseNumber(pricePerKwhText) ?? 0,
            idlePricePerMinute: parseNumber(idlePriceText) ?? 0,
            graceMinutes: Int(parseNumber(graceMinutesText) ?? 15),
            targetSocPercent: targetSocPercent,
            powerKw: currentPowerKw(for: snapshot))
    }

    func estimate(for snapshot: TelemetrySnapshot) -> ChargingEstimate {
        ChargingCalculator.estimate(
            currentSocPercent: snapshot.evSocPercent ?? 0,
            inputs: currentInputs(for: snapshot))
    }

    func saveChargingPlan() async {
        guard let vin, let snapshot = status else { return }
        let power = currentPowerKw(for: snapshot)
        let type = detectedChargerType ?? ChargingDefaults.chargerType(powerKw: power)
        let request = ChargingPlanRequest(
            targetSocPercent: targetSocPercent,
            autoStop: autoStop,
            chargerType: type,
            activationFee: parseNumber(activationFeeText) ?? 0,
            pricePerKwh: parseNumber(pricePerKwhText) ?? 0,
            idlePricePerMinute: parseNumber(idlePriceText) ?? 0,
            idleGraceMinutes: Int(parseNumber(graceMinutesText) ?? 15),
            startPowerKw: power)
        isSending = true
        defer { isSending = false }
        do {
            let plan: ChargingPlanDto = try await api.post("/api/vehicles/\(vin)/charging-plans", body: request)
            activePlan = plan
            loadedPlanID = plan.id
            sessionPlanSaved = true
            planHistory.removeAll { $0.id == plan.id }
            planHistory.insert(plan, at: 0)
            actionMessage = "Plano de recarga aplicado."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func finishActivePlan() async {
        guard let vin, let plan = activePlan else { return }
        do {
            let finished: ChargingPlanDto = try await api.postWithoutBodyDecodable("/api/vehicles/\(vin)/charging-plans/\(plan.id)/finish")
            activePlan = nil
            planHistory.insert(finished, at: 0)
            actionMessage = "Recarga finalizada."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func sendCommand(_ command: String, value: String) async {
        guard let vin else { return }
        isSending = true
        defer { isSending = false }
        do {
            try await api.postEmpty("/api/vehicles/\(vin)/commands/\(command)", body: CommandRequest(value: value))
            actionMessage = "Comando \(command) enviado."
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func lockNow() async {
        await sendCommand("lock", value: "True")
        await refreshOnce(includeSlow: false)
    }

    func refreshCar() async {
        await sendCommand("refresh", value: "force")
        actionMessage = "Pedindo ao carro para atualizar o estado."
        await refreshOnce(includeSlow: false)
    }

    func stopCharging() async {
        await sendCommand("charging", value: "false")
        await refreshOnce(includeSlow: false)
    }

    func turnOffHeating() async {
        await sendCommand("seat-left", value: "0")
        await sendCommand("seat-right", value: "0")
        await sendCommand("steering-wheel-heating", value: "false")
        await refreshOnce(includeSlow: false)
    }

    func cancelAlert(_ alert: SafetyAlertDto) async {
        guard let vin else { return }
        alerts.removeAll { $0.id == alert.id }
        do {
            try await api.postWithoutBody("/api/vehicles/\(vin)/safety/\(alert.id)/cancel")
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    // MARK: Live Activity

    private func syncLiveActivity() async {
        guard ActivityAuthorizationInfo().areActivitiesEnabled else { return }
        let activities = Activity<ChargingActivityAttributes>.activities
        guard let snapshot = status, snapshot.mode == .charging, let soc = snapshot.evSocPercent else {
            for activity in activities {
                await activity.end(nil, dismissalPolicy: .immediate)
            }
            return
        }

        let now = Date()
        if !activities.isEmpty, now.timeIntervalSince(lastLiveActivityUpdate) < 8 { return }
        lastLiveActivityUpdate = now

        let estimate = estimate(for: snapshot)
        let state = ChargingActivityAttributes.ContentState(
            socPercent: soc,
            targetSocPercent: targetSocPercent,
            powerKw: currentPowerKw(for: snapshot),
            minutesRemaining: estimate.timeMinutes,
            totalCost: estimate.totalCost,
            isCharging: true,
            autoStop: autoStop,
            updatedAt: now)
        if let existing = activities.first {
            await existing.update(ActivityContent(state: state, staleDate: nil))
        } else {
            _ = try? await Activity<ChargingActivityAttributes>.request(
                attributes: ChargingActivityAttributes(vehicleName: AppConfig.vehicleName),
                content: ActivityContent(state: state, staleDate: nil),
                pushType: nil)
        }
    }

    // MARK: Notifications

    private func requestNotificationPermission() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in }
    }

    private func notifyNewAlerts(_ newAlerts: [SafetyAlertDto]) {
        let newOnes = newAlerts.filter { !seenAlertIDs.contains($0.id) }
        for alert in newOnes {
            seenAlertIDs.insert(alert.id)
            let content = UNMutableNotificationContent()
            content.title = alert.title
            content.body = alert.message
            content.sound = .default
            let request = UNNotificationRequest(identifier: alert.id, content: content, trigger: nil)
            UNUserNotificationCenter.current().add(request)
        }
    }

    // MARK: Helpers

    private func parseNumber(_ text: String) -> Double? {
        Double(text.replacingOccurrences(of: ",", with: ".").trimmingCharacters(in: .whitespacesAndNewlines))
    }

    private func format(_ value: Double) -> String {
        if value == value.rounded() { return String(format: "%.0f", value) }
        return String(format: "%.2f", value)
    }

    func secondsLeft(for alert: SafetyAlertDto) -> Int? {
        guard let deadline = DateParsing.parse(alert.deadlineAt) else {
            return alert.secondsLeft.map { Int($0) }
        }
        return max(0, Int(deadline.timeIntervalSinceNow.rounded()))
    }
}

private extension APIClient {
    func postWithoutBodyDecodable<T: Decodable>(_ path: String) async throws -> T {
        var request = URLRequest(url: pathURL(path))
        request.httpMethod = "POST"
        request.setValue("Bearer \(AppConfig.deviceToken)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) else {
            throw APIError.http((response as? HTTPURLResponse)?.statusCode ?? 0, String(data: data, encoding: .utf8) ?? "")
        }
        return try JSONDecoder().decode(T.self, from: data)
    }

    func pathURL(_ path: String) -> URL {
        var components = URLComponents(url: AppConfig.baseURL, resolvingAgainstBaseURL: false)!
        components.path = path.hasPrefix("/") ? path : "/" + path
        return components.url!
    }
}
