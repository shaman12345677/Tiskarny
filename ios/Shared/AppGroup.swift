import Foundation

/// Sdílené App Group klíče (app + widget). VPN stav zapisuje i tunnel přes `AppGroupConstants` se stejnými klíči.
enum AppGroup {
    static let id = "group.cz.samek.tiskarny"
    static let baseURLKey = "baseURL"
    static let tokenKey = "apiToken"
    static let summaryKey = "cachedSummary"
    static let printersKey = "cachedPrinters"
    static let problemsKey = "cachedProblems"
    static let alertsKey = "cachedAlerts"
    static let cacheUpdatedAtKey = "cacheUpdatedAt"
    static let vpnConnectedKey = "vpnConnected"
    static let vpnUpdatedAtKey = "vpnUpdatedAt"

    /// Po této době je `vpnConnected` jen tip, ne jistota.
    static let vpnFreshnessSeconds: TimeInterval = 5 * 60

    static var defaults: UserDefaults {
        UserDefaults(suiteName: id) ?? .standard
    }

    static var isVpnConnected: Bool {
        defaults.bool(forKey: vpnConnectedKey)
    }

    /// `true` jen když tunnel nedávno nahlásil připojení.
    static var isVpnConnectedFresh: Bool {
        guard isVpnConnected else { return false }
        let updated = defaults.double(forKey: vpnUpdatedAtKey)
        guard updated > 0 else { return false }
        return Date().timeIntervalSince1970 - updated < vpnFreshnessSeconds
    }

    static var cacheUpdatedAt: Date? {
        let t = defaults.double(forKey: cacheUpdatedAtKey)
        guard t > 0 else { return nil }
        return Date(timeIntervalSince1970: t)
    }

    static func setVpnConnected(_ connected: Bool) {
        defaults.set(connected, forKey: vpnConnectedKey)
        defaults.set(Date().timeIntervalSince1970, forKey: vpnUpdatedAtKey)
        defaults.synchronize()
    }

    static func setCacheUpdatedAt(_ date: Date = .now) {
        defaults.set(date.timeIntervalSince1970, forKey: cacheUpdatedAtKey)
    }

    static func loadProblems() -> [PrinterListItemDto] {
        defaults.data(forKey: problemsKey).flatMap {
            try? JSONDecoder.iso8601.decode([PrinterListItemDto].self, from: $0)
        } ?? []
    }

    static func deepLinkURL(printerId: UUID? = nil, alerts: Bool = false) -> URL {
        if let printerId {
            return URL(string: "tiskarny://printer/\(printerId.uuidString)")!
        }
        if alerts {
            return URL(string: "tiskarny://alerts")!
        }
        return URL(string: "tiskarny://home")!
    }
}
