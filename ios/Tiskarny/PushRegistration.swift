import Foundation
import UIKit
import UserNotifications

@MainActor
final class PushRegistration: ObservableObject {
    static let shared = PushRegistration()

    @Published var lastError: String?
    @Published var statusText: String = "Zatím bez tokenu"
    @Published private(set) var hasLocalToken = false
    @Published private(set) var registeredOnServer = false

    private var pendingToken: String?
    private var registeredToken: String?

    private init() {
        pendingToken = UserDefaults.standard.string(forKey: "apnsDeviceToken")
        hasLocalToken = !(pendingToken ?? "").isEmpty
        refreshStatus()
    }

    func requestAuthorizationAndRegister() async {
        let center = UNUserNotificationCenter.current()
        let settings = await center.notificationSettings()
        if settings.authorizationStatus == .denied {
            lastError = "Notifikace jsou vypnuté v Nastavení iOS."
            refreshStatus()
            return
        }

        do {
            let granted = try await center.requestAuthorization(options: [.alert, .sound, .badge])
            guard granted else {
                lastError = "Notifikace nebyly povoleny."
                refreshStatus()
                return
            }
            UIApplication.shared.registerForRemoteNotifications()
            lastError = nil
            refreshStatus()
        } catch {
            lastError = error.localizedDescription
            refreshStatus()
        }
    }

    func didReceiveToken(_ hex: String) async {
        pendingToken = hex
        hasLocalToken = true
        UserDefaults.standard.set(hex, forKey: "apnsDeviceToken")
        lastError = nil
        refreshStatus()
        await syncWithServerIfPossible()
    }

    func syncWithServerIfPossible() async {
        guard let token = pendingToken, !token.isEmpty else {
            refreshStatus()
            return
        }
        guard let client = try? SessionStore.pushClient() else {
            lastError = "Nejdřív se přihlas (WireGuard + server)."
            registeredOnServer = false
            refreshStatus()
            return
        }
        do {
            try await client.registerDevice(token: token, production: Self.usesProductionApns)
            registeredToken = token
            registeredOnServer = true
            lastError = nil
        } catch {
            registeredOnServer = false
            lastError = error.localizedDescription
        }
        refreshStatus()
    }

    func unregisterFromServer() async {
        guard let token = pendingToken ?? registeredToken else { return }
        guard let client = try? SessionStore.pushClient() else { return }
        _ = try? await client.unregisterDevice(token: token)
        registeredOnServer = false
        refreshStatus()
    }

    private func refreshStatus() {
        if registeredOnServer {
            statusText = "Registrováno na serveru"
        } else if hasLocalToken {
            statusText = "Token je, čeká na odeslání na server"
        } else {
            statusText = "Zatím bez tokenu (fyzický iPhone + povolené notifikace)"
        }
    }

    /// Xcode debug = sandbox; TestFlight / App Store / Release = production.
    private static var usesProductionApns: Bool {
        #if DEBUG
        return false
        #else
        return true
        #endif
    }
}
