import Foundation

enum AppGroup {
    static let id = "group.cz.samek.tiskarny"
    static let baseURLKey = "baseURL"
    static let tokenKey = "apiToken"
    static let summaryKey = "cachedSummary"
    static let printersKey = "cachedPrinters"

    static var defaults: UserDefaults {
        UserDefaults(suiteName: id) ?? .standard
    }
}
