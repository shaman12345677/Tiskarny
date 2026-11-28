import Foundation

struct LoginResponse: Decodable, Sendable {
    let token: String
    let expiresUtc: Date
    let appVersion: String
}

struct SummaryDto: Codable, Sendable {
    let errors: Int
    let warnings: Int
    let offline: Int
    let paused: Int
    let total: Int
    let intervalText: String
    let appVersion: String

    var problemCount: Int { errors + warnings + offline }
}

struct PrinterListItemDto: Codable, Identifiable, Sendable {
    let id: UUID
    let name: String
    let host: String
    let location: String?
    let status: String
    let statusLabel: String
    let message: String
    let online: Bool
    let enabled: Bool
    let lastPollUtc: Date?
    let lowestTonerPercent: Int?
    let model: String?
    let display: String?
    let supplies: [SupplyDto]
    let pageCount: Int?
    let pageCountMono: Int?
    let pageCountColor: Int?
    let lifetimeText: String?
    let thisMonthText: String?

    init(
        id: UUID,
        name: String,
        host: String,
        location: String?,
        status: String,
        statusLabel: String,
        message: String,
        online: Bool,
        enabled: Bool,
        lastPollUtc: Date?,
        lowestTonerPercent: Int?,
        model: String? = nil,
        display: String? = nil,
        supplies: [SupplyDto] = [],
        pageCount: Int? = nil,
        pageCountMono: Int? = nil,
        pageCountColor: Int? = nil,
        lifetimeText: String? = nil,
        thisMonthText: String? = nil
    ) {
        self.id = id
        self.name = name
        self.host = host
        self.location = location
        self.status = status
        self.statusLabel = statusLabel
        self.message = message
        self.online = online
        self.enabled = enabled
        self.lastPollUtc = lastPollUtc
        self.lowestTonerPercent = lowestTonerPercent
        self.model = model
        self.display = display
        self.supplies = supplies
        self.pageCount = pageCount
        self.pageCountMono = pageCountMono
        self.pageCountColor = pageCountColor
        self.lifetimeText = lifetimeText
        self.thisMonthText = thisMonthText
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(UUID.self, forKey: .id)
        name = try c.decode(String.self, forKey: .name)
        host = try c.decode(String.self, forKey: .host)
        location = try c.decodeIfPresent(String.self, forKey: .location)
        status = try c.decode(String.self, forKey: .status)
        statusLabel = try c.decode(String.self, forKey: .statusLabel)
        message = try c.decode(String.self, forKey: .message)
        online = try c.decode(Bool.self, forKey: .online)
        enabled = try c.decode(Bool.self, forKey: .enabled)
        lastPollUtc = try c.decodeIfPresent(Date.self, forKey: .lastPollUtc)
        lowestTonerPercent = try c.decodeIfPresent(Int.self, forKey: .lowestTonerPercent)
        model = try c.decodeIfPresent(String.self, forKey: .model)
        display = try c.decodeIfPresent(String.self, forKey: .display)
        supplies = try c.decodeIfPresent([SupplyDto].self, forKey: .supplies) ?? []
        pageCount = try c.decodeIfPresent(Int.self, forKey: .pageCount)
        pageCountMono = try c.decodeIfPresent(Int.self, forKey: .pageCountMono)
        pageCountColor = try c.decodeIfPresent(Int.self, forKey: .pageCountColor)
        lifetimeText = try c.decodeIfPresent(String.self, forKey: .lifetimeText)
        thisMonthText = try c.decodeIfPresent(String.self, forKey: .thisMonthText)
    }

    var metaLine: String {
        [host, location, model]
            .compactMap { value in
                let t = value?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                return t.isEmpty ? nil : t
            }
            .joined(separator: " · ")
    }

    var footerLine: String {
        var parts: [String] = []
        if let lastPollUtc {
            parts.append(Self.relativePoll(lastPollUtc))
        } else {
            parts.append("zatím nezkontrolováno")
        }
        if let lifetimeText, !lifetimeText.isEmpty {
            parts.append(lifetimeText)
        }
        if let thisMonthText, !thisMonthText.isEmpty {
            parts.append("tento měsíc \(thisMonthText)")
        }
        return parts.joined(separator: " · ")
    }

    private static func relativePoll(_ date: Date) -> String {
        let formatter = RelativeDateTimeFormatter()
        formatter.locale = Locale(identifier: "cs_CZ")
        formatter.unitsStyle = .short
        return formatter.localizedString(for: date, relativeTo: Date())
    }
}

struct SupplyDto: Codable, Identifiable, Sendable {
    var id: String { "\(kind)-\(name)-\(color)" }
    let name: String
    let kind: String
    let color: String
    let percent: Int?
}

struct AlertDto: Codable, Identifiable, Sendable {
    let id: UUID
    let printerId: UUID
    let printerName: String
    let severity: String
    let message: String
    let createdUtc: Date
    let isRead: Bool
}

struct PrinterDetailDto: Codable, Identifiable, Sendable {
    let id: UUID
    let name: String
    let host: String
    let location: String?
    let status: String
    let statusLabel: String
    let message: String
    let online: Bool
    let enabled: Bool
    let model: String?
    let serial: String?
    let display: String?
    let pageCount: Int?
    let pageCountMono: Int?
    let pageCountColor: Int?
    let lastPollUtc: Date?
    let lastSuccessUtc: Date?
    let supplies: [SupplyDto]
    let recentAlerts: [AlertDto]
}

struct APIErrorBody: Decodable {
    let error: String?
}
