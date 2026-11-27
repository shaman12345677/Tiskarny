import Foundation
import UIKit
import UserNotifications

@MainActor
final class PushRegistration: ObservableObject {
    static let shared = PushRegistration()

    @Published var lastError: String?
    private var pendingToken: String?
    private var registeredToken: String?

    private init() {
        pendingToken = UserDefaults.standard.string(forKey: "apnsDeviceToken")
    }

    func requestAuthorizationAndRegister() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { granted, error in
            Task { @MainActor in
                if let error {
                    self.lastError = error.localizedDescription
                }
                guard granted else { return }
                UIApplication.shared.registerForRemoteNotifications()
            }
        }
    }

    func didReceiveToken(_ hex: String) async {
        pendingToken = hex
        UserDefaults.standard.set(hex, forKey: "apnsDeviceToken")
        await syncWithServerIfPossible()
    }

    func syncWithServerIfPossible() async {
        guard let token = pendingToken, !token.isEmpty else { return }
        guard let client = try? SessionStore.pushClient() else { return }
        do {
            try await client.registerDevice(token: token)
            registeredToken = token
            lastError = nil
        } catch {
            lastError = error.localizedDescription
        }
    }

    func unregisterFromServer() async {
        guard let token = pendingToken ?? registeredToken else { return }
        guard let client = try? SessionStore.pushClient() else { return }
        _ = try? await client.unregisterDevice(token: token)
    }
}
