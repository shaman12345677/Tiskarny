import Foundation

enum AppGroup {
    static let id = "group.cz.samek.tiskarny"
    static let baseURLKey = "baseURL"
    static let tokenKey = "apiToken"
    static let summaryKey = "cachedSummary"
    static let printersKey = "cachedPrinters"
    static let vpnConnectedKey = "vpnConnected"
    static let vpnUpdatedAtKey = "vpnUpdatedAt"

    static var defaults: UserDefaults {
        UserDefaults(suiteName: id) ?? .standard
    }

    static var isVpnConnected: Bool {
        defaults.bool(forKey: vpnConnectedKey)
    }

    static func setVpnConnected(_ connected: Bool) {
        defaults.set(connected, forKey: vpnConnectedKey)
        defaults.set(Date().timeIntervalSince1970, forKey: vpnUpdatedAtKey)
        defaults.synchronize()
    }
}
