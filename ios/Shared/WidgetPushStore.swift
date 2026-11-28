import Foundation
import WidgetKit

enum WidgetPushStore {
    /// Payload z APNs (`tiskarny`) → App Group cache pro widget (bez VPN).
    /// Summary + problems — plný seznam tiskáren (`cachedPrinters`) se nepřepisuje.
    static func apply(userInfo: [AnyHashable: Any]) {
        guard let root = userInfo["tiskarny"] as? [String: Any] else { return }

        let summary = SummaryDto(
            errors: intValue(root["errors"]),
            warnings: intValue(root["warnings"]),
            offline: intValue(root["offline"]),
            paused: intValue(root["paused"]),
            total: intValue(root["total"]),
            intervalText: root["intervalText"] as? String ?? "",
            appVersion: root["appVersion"] as? String ?? ""
        )

        var problems: [PrinterListItemDto] = []
        if let rows = root["problems"] as? [[String: Any]] {
            problems = rows.compactMap(parseProblem)
        }

        let defaults = AppGroup.defaults
        let encoder = JSONEncoder.iso8601
        if let data = try? encoder.encode(summary) {
            defaults.set(data, forKey: AppGroup.summaryKey)
        }
        if let data = try? encoder.encode(problems) {
            defaults.set(data, forKey: AppGroup.problemsKey)
        }
        AppGroup.setCacheUpdatedAt()
        defaults.synchronize()
        WidgetCenter.shared.reloadAllTimelines()
    }

    private static func parseProblem(_ dict: [String: Any]) -> PrinterListItemDto? {
        let idString = dict["id"] as? String ?? ""
        guard let id = UUID(uuidString: idString) else { return nil }
        return PrinterListItemDto(
            id: id,
            name: dict["name"] as? String ?? "Tiskárna",
            host: dict["host"] as? String ?? "",
            location: dict["location"] as? String,
            status: dict["status"] as? String ?? "warning",
            statusLabel: dict["statusLabel"] as? String ?? "Varování",
            message: dict["message"] as? String ?? "",
            online: dict["online"] as? Bool ?? true,
            enabled: dict["enabled"] as? Bool ?? true,
            lastPollUtc: nil,
            lowestTonerPercent: dict["lowestTonerPercent"] as? Int,
            model: dict["model"] as? String,
            display: dict["display"] as? String
        )
    }

    private static func intValue(_ any: Any?) -> Int {
        if let i = any as? Int { return i }
        if let n = any as? NSNumber { return n.intValue }
        if let s = any as? String, let i = Int(s) { return i }
        return 0
    }
}
