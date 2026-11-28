import WidgetKit
import SwiftUI

struct Provider: TimelineProvider {
    func placeholder(in context: Context) -> StatusEntry {
        StatusEntry(
            date: .now,
            summary: SummaryDto(
                errors: 1, warnings: 1, offline: 1, paused: 0, total: 12,
                intervalText: "1 min", appVersion: ""
            ),
            problems: [
                PrinterListItemDto(
                    id: UUID(),
                    name: "Jídelna",
                    host: "192.168.0.50",
                    location: nil,
                    status: "warning",
                    statusLabel: "Varování",
                    message: "Málo toneru",
                    online: true,
                    enabled: true,
                    lastPollUtc: .now,
                    lowestTonerPercent: 8
                )
            ],
            message: nil,
            vpnConnected: true,
            fromCache: false,
            updatedAt: .now
        )
    }

    func getSnapshot(in context: Context, completion: @escaping (StatusEntry) -> Void) {
        Task { completion(await refreshAndLoad()) }
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<StatusEntry>) -> Void) {
        Task {
            let entry = await refreshAndLoad()
            let next = Calendar.current.date(byAdding: .minute, value: 15, to: .now)
                ?? .now.addingTimeInterval(900)
            completion(Timeline(entries: [entry], policy: .after(next)))
        }
    }

    private func problemList(from defaults: UserDefaults) -> [PrinterListItemDto] {
        let problems = defaults.data(forKey: AppGroup.problemsKey).flatMap {
            try? JSONDecoder.iso8601.decode([PrinterListItemDto].self, from: $0)
        }
        if let problems, !problems.isEmpty { return problems }
        let printers = defaults.data(forKey: AppGroup.printersKey).flatMap {
            try? JSONDecoder.iso8601.decode([PrinterListItemDto].self, from: $0)
        } ?? []
        return printers.filter { ["error", "warning", "offline"].contains($0.status) }
    }

    private func cachedEntry(date: Date, message: String?) -> StatusEntry {
        let defaults = AppGroup.defaults
        let summary = defaults.data(forKey: AppGroup.summaryKey).flatMap {
            try? JSONDecoder.iso8601.decode(SummaryDto.self, from: $0)
        }
        return StatusEntry(
            date: date,
            summary: summary,
            problems: problemList(from: defaults),
            message: message,
            vpnConnected: AppGroup.isVpnConnectedFresh,
            fromCache: true,
            updatedAt: AppGroup.cacheUpdatedAt
        )
    }

    private func refreshAndLoad() async -> StatusEntry {
        let defaults = AppGroup.defaults
        let vpnFresh = AppGroup.isVpnConnectedFresh
        guard let baseText = defaults.string(forKey: AppGroup.baseURLKey),
              let token = defaults.string(forKey: AppGroup.tokenKey),
              !token.isEmpty else {
            return StatusEntry(
                date: .now,
                summary: nil,
                problems: [],
                message: "Přihlaste se jednou v app",
                vpnConnected: vpnFresh,
                fromCache: true,
                updatedAt: AppGroup.cacheUpdatedAt
            )
        }

        do {
            let base = try APIClient.normalizedBaseURL(from: baseText)
            let client = APIClient(baseURL: base, token: token)
            let summary = try await client.summary()
            let printers = try await client.printers()
            let problems = printers.filter { ["error", "warning", "offline"].contains($0.status) }
            let encoder = JSONEncoder.iso8601
            if let data = try? encoder.encode(summary) {
                defaults.set(data, forKey: AppGroup.summaryKey)
            }
            if let data = try? encoder.encode(printers) {
                defaults.set(data, forKey: AppGroup.printersKey)
            }
            if let data = try? encoder.encode(problems) {
                defaults.set(data, forKey: AppGroup.problemsKey)
            }
            AppGroup.setCacheUpdatedAt()
            return StatusEntry(
                date: .now,
                summary: summary,
                problems: problems,
                message: nil,
                vpnConnected: AppGroup.isVpnConnectedFresh,
                fromCache: false,
                updatedAt: .now
            )
        } catch {
            let cached = cachedEntry(date: .now, message: nil)
            let hint: String
            if vpnFresh {
                hint = "Nepodařilo se obnovit · cache"
            } else if AppGroup.isVpnConnected {
                hint = "VPN stav nejistý · cache"
            } else {
                hint = "Zapněte WireGuard v app"
            }
            if cached.summary == nil && cached.problems.isEmpty {
                return StatusEntry(
                    date: .now,
                    summary: nil,
                    problems: [],
                    message: hint,
                    vpnConnected: vpnFresh,
                    fromCache: true,
                    updatedAt: AppGroup.cacheUpdatedAt
                )
            }
            return StatusEntry(
                date: cached.date,
                summary: cached.summary,
                problems: cached.problems,
                message: hint,
                vpnConnected: vpnFresh,
                fromCache: true,
                updatedAt: cached.updatedAt
            )
        }
    }
}

struct StatusEntry: TimelineEntry {
    let date: Date
    let summary: SummaryDto?
    let problems: [PrinterListItemDto]
    let message: String?
    let vpnConnected: Bool
    let fromCache: Bool
    let updatedAt: Date?
}

struct TiskarnyWidget: Widget {
    let kind = "TiskarnyWidget"

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: kind, provider: Provider()) { entry in
            StatusWidgetView(entry: entry)
                .containerBackground(.fill.tertiary, for: .widget)
                .widgetURL(Self.url(for: entry))
        }
        .configurationDisplayName("Tiskárny")
        .description("Stav tiskáren: push ze serveru (bez VPN) nebo živě přes WireGuard.")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge])
    }

    private static func url(for entry: StatusEntry) -> URL {
        if let first = entry.problems.first {
            return AppGroup.deepLinkURL(printerId: first.id)
        }
        if (entry.summary?.problemCount ?? 0) > 0 {
            return AppGroup.deepLinkURL(alerts: true)
        }
        return AppGroup.deepLinkURL()
    }
}

struct StatusWidgetView: View {
    @Environment(\.widgetFamily) private var family
    let entry: StatusEntry

    private var problemLimit: Int {
        switch family {
        case .systemSmall: return 1
        case .systemMedium: return 2
        case .systemLarge: return 5
        default: return 2
        }
    }

    private var problemPrinters: [PrinterListItemDto] {
        Array(entry.problems.prefix(problemLimit))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            header
                .layoutPriority(2)

            if family != .systemSmall {
                summaryChips
                    .layoutPriority(1)
            }

            Group {
                mainContent
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .layoutPriority(0)

            footer
                .layoutPriority(2)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }

    private var header: some View {
        HStack(alignment: .center, spacing: 6) {
            Text("Tiskárny")
                .font(.headline)
            Spacer(minLength: 4)
            if family == .systemSmall, let summary = entry.summary {
                Text("\(summary.problemCount)")
                    .font(.headline.monospacedDigit())
                    .foregroundStyle(summary.problemCount == 0 ? .green : .red)
            }
            Label {
                Text(entry.vpnConnected ? "WG" : "WG")
                    .font(.caption2.weight(.semibold))
            } icon: {
                Image(systemName: entry.vpnConnected ? "lock.shield.fill" : "lock.shield")
            }
            .font(.caption)
            .foregroundStyle(entry.vpnConnected ? .green : .secondary)
            .accessibilityLabel(entry.vpnConnected ? "WireGuard zapnutý" : "WireGuard vypnutý")
        }
    }

    @ViewBuilder
    private var summaryChips: some View {
        if let summary = entry.summary {
            HStack(spacing: 10) {
                Label("\(summary.errors)", systemImage: "xmark.octagon.fill")
                    .foregroundStyle(.red)
                Label("\(summary.warnings)", systemImage: "exclamationmark.triangle.fill")
                    .foregroundStyle(.orange)
                Label("\(summary.offline)", systemImage: "wifi.slash")
                    .foregroundStyle(.purple)
                Spacer(minLength: 0)
            }
            .font(.caption)
            .labelStyle(.titleAndIcon)
        }
    }

    @ViewBuilder
    private var mainContent: some View {
        if let summary = entry.summary {
            if summary.problemCount == 0 {
                HStack(spacing: 6) {
                    Image(systemName: "checkmark.circle.fill")
                        .foregroundStyle(.green)
                    Text("Vše v pořádku · \(summary.total)")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            } else if !problemPrinters.isEmpty {
                VStack(alignment: .leading, spacing: family == .systemLarge ? 7 : 5) {
                    ForEach(problemPrinters) { printer in
                        WidgetProblemRow(
                            printer: printer,
                            detailed: family == .systemLarge
                        )
                    }
                    if entry.problems.count > problemPrinters.count {
                        Text("+\(entry.problems.count - problemPrinters.count) dalších")
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                    }
                }
            } else {
                Text("\(summary.problemCount) problémů — otevřete app")
                    .font(.caption)
                    .foregroundStyle(.red)
            }
        } else if let message = entry.message {
            Text(message)
                .font(.caption)
                .foregroundStyle(.secondary)
        } else {
            Text("Přihlaste se jednou v app")
                .font(.caption)
                .foregroundStyle(.secondary)
        }
    }

    /// Stav obnovy / WireGuard — vždy dole viditelný.
    private var footer: some View {
        HStack(alignment: .firstTextBaseline, spacing: 4) {
            Text(statusLine)
                .font(.caption2)
                .foregroundStyle(.secondary)
                .lineLimit(2)
                .minimumScaleFactor(0.85)
            Spacer(minLength: 4)
            if let updatedAt = entry.updatedAt {
                Text(updatedAt.formatted(date: .omitted, time: .shortened))
                    .font(.caption2)
                    .foregroundStyle(.tertiary)
            }
        }
    }

    private var statusLine: String {
        if let message = entry.message, !message.isEmpty {
            return message
        }
        if entry.fromCache {
            if entry.vpnConnected {
                return "Cache · WireGuard je zapnutý"
            }
            return "Z push / cache · bez živého WireGuard"
        }
        if entry.vpnConnected {
            return "Živě přes WireGuard"
        }
        return "Data z posledního spojení"
    }
}

private struct WidgetProblemRow: View {
    let printer: PrinterListItemDto
    var detailed: Bool = false

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(alignment: .center, spacing: 6) {
                Circle()
                    .fill(StatusStyle.color(for: printer.status))
                    .frame(width: 7, height: 7)
                Text(printer.name)
                    .font(.caption.weight(.semibold))
                    .lineLimit(1)
                Spacer(minLength: 4)
                StatusBadge(status: printer.status, label: printer.statusLabel, compact: true)
            }

            Text(printer.message)
                .font(.caption2)
                .foregroundStyle(.secondary)
                .lineLimit(detailed ? 2 : 1)

            if detailed, let toner = printer.lowestTonerPercent {
                Text("Toner \(toner)%")
                    .font(.caption2.monospacedDigit())
                    .foregroundStyle(StatusStyle.tonerLevelColor(toner))
            }
        }
    }
}
