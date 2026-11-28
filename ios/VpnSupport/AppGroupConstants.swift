import Foundation

/// Konstanty pro Packet Tunnel (VpnSupport). Stejné App Group klíče jako `AppGroup` v Shared.
enum AppGroupConstants {
    static let id = "group.cz.samek.tiskarny"
    static let tunnelBundleId = "cz.samek.tiskarny.network"
    static let tunnelDisplayName = "Tiskárny"
    static let keychainService = "cz.samek.tiskarny.wireguard"
    static let wgQuickConfigKey = "WgQuickConfig"
    static let vpnConnectedKey = "vpnConnected"
    static let vpnUpdatedAtKey = "vpnUpdatedAt"

    /// Tunnel i app zapisují stav pro widget (App Group) — stejná sémantika jako `AppGroup.setVpnConnected`.
    static func setVpnConnected(_ connected: Bool) {
        let defaults = UserDefaults(suiteName: id) ?? .standard
        defaults.set(connected, forKey: vpnConnectedKey)
        defaults.set(Date().timeIntervalSince1970, forKey: vpnUpdatedAtKey)
        defaults.synchronize()
    }

    static var isVpnConnected: Bool {
        (UserDefaults(suiteName: id) ?? .standard).bool(forKey: vpnConnectedKey)
    }
}
