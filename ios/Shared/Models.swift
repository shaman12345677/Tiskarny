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
