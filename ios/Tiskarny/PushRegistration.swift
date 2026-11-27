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

    func requestAuthorizationAndRegister() {
        UNUserNotificationCenter.current().getNotificationSettings { settings in
            Task { @MainActor in
                switch settings.authorizationStatus {
                case .denied:
                    self.lastError = "Notifikace jsou vypnuté v Nastavení iOS."
                    self.refreshStatus()
                    return
                case .notDetermined:
                    break
                default:
                    break
                }

                UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { granted, error in
                    Task { @MainActor in
                        if let error {
                            self.lastError = error.localizedDescription
                        }
                        guard granted else {
                            self.lastError = "Notifikace nebyly povoleny."
                            self.refreshStatus()
                            return
                        }
                        UIApplication.shared.registerForRemoteNotifications()
                        self.refreshStatus()
                    }
                }
            }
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
            try await client.registerDevice(token: token)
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
}
