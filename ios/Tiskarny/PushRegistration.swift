import Foundation
import UIKit
import UserNotifications

@MainActor
final class PushRegistration: ObservableObject {
    static let shared = PushRegistration()

    private static let tokenKey = "apnsDeviceToken"
    private static let registeredTokenKey = "apnsRegisteredToken"
    private static let registeredFlagKey = "apnsRegisteredOnServer"

    @Published var lastError: String?
    @Published var statusText: String = "Zatím bez tokenu"
    @Published private(set) var hasLocalToken = false
    @Published private(set) var registeredOnServer = false

    private var pendingToken: String?
    private var registeredToken: String?

    private init() {
        let defaults = UserDefaults.standard
        pendingToken = defaults.string(forKey: Self.tokenKey)
        registeredToken = defaults.string(forKey: Self.registeredTokenKey)
        registeredOnServer = defaults.bool(forKey: Self.registeredFlagKey)
            && !(registeredToken ?? "").isEmpty
            && registeredToken == pendingToken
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
        UserDefaults.standard.set(hex, forKey: Self.tokenKey)
        if registeredToken != hex {
            registeredOnServer = false
            UserDefaults.standard.set(false, forKey: Self.registeredFlagKey)
        }
        lastError = nil
        refreshStatus()
        await syncWithServerIfPossible()
    }

    func syncWithServerIfPossible() async {
        guard let token = pendingToken, !token.isEmpty else {
            refreshStatus()
            return
        }
        if registeredOnServer, registeredToken == token {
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
            UserDefaults.standard.set(token, forKey: Self.registeredTokenKey)
            UserDefaults.standard.set(true, forKey: Self.registeredFlagKey)
            lastError = nil
        } catch {
            registeredOnServer = false
            UserDefaults.standard.set(false, forKey: Self.registeredFlagKey)
            lastError = error.localizedDescription
        }
        refreshStatus()
    }

    func unregisterFromServer() async {
        guard let token = pendingToken ?? registeredToken else { return }
        guard let client = try? SessionStore.pushClient() else { return }
        _ = try? await client.unregisterDevice(token: token)
        registeredOnServer = false
        registeredToken = nil
        UserDefaults.standard.removeObject(forKey: Self.registeredTokenKey)
        UserDefaults.standard.set(false, forKey: Self.registeredFlagKey)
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
