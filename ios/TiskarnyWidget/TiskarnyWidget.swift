import WidgetKit
import SwiftUI

struct Provider: TimelineProvider {
    func placeholder(in context: Context) -> StatusEntry {
        StatusEntry(
            date: .now,
            summary: nil,
            printers: [],
            message: "Načítám…",
            vpnConnected: false,
            fromCache: true
        )
    }

    func getSnapshot(in context: Context, completion: @escaping (StatusEntry) -> Void) {
        Task {
            completion(await refreshAndLoad())
        }
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<StatusEntry>) -> Void) {
        Task {
            let entry = await refreshAndLoad()
            // Widget si data bere ze serveru sám (když je VPN nahoře).
            let next = Calendar.current.date(byAdding: .minute, value: 15, to: .now)
                ?? .now.addingTimeInterval(900)
            completion(Timeline(entries: [entry], policy: .after(next)))
        }
    }

    private func cachedEntry(date: Date, message: String?) -> StatusEntry {
        let defaults = AppGroup.defaults
        let summary = defaults.data(forKey: AppGroup.summaryKey).flatMap {
            try? JSONDecoder.iso8601.decode(SummaryDto.self, from: $0)
        }
        let printers = defaults.data(forKey: AppGroup.printersKey).flatMap {
            try? JSONDecoder.iso8601.decode([PrinterListItemDto].self, from: $0)
        } ?? []
        return StatusEntry(
            date: date,
            summary: summary,
            printers: printers,
            message: message,
            vpnConnected: AppGroup.isVpnConnected,
            fromCache: true
        )
    }

    /// Nezávisle na otevřené app — stačí přihlášení + běžící WireGuard tunnel.
    private func refreshAndLoad() async -> StatusEntry {
        let defaults = AppGroup.defaults
        guard let baseText = defaults.string(forKey: AppGroup.baseURLKey),
              let token = defaults.string(forKey: AppGroup.tokenKey),
              !token.isEmpty else {
            return StatusEntry(
                date: .now,
                summary: nil,
                printers: [],
                message: "Přihlaste se jednou v app",
                vpnConnected: AppGroup.isVpnConnected,
                fromCache: true
            )
        }

        do {
            let base = try APIClient.normalizedBaseURL(from: baseText)
            let client = APIClient(baseURL: base, token: token)
            let summary = try await client.summary()
            let printers = try await client.printers()
            let encoder = JSONEncoder.iso8601
            if let data = try? encoder.encode(summary) {
                defaults.set(data, forKey: AppGroup.summaryKey)
            }
            if let data = try? encoder.encode(printers) {
                defaults.set(data, forKey: AppGroup.printersKey)
            }
            // Úspěšný dotaz ⇒ síť (VPN) funguje
            AppGroup.setVpnConnected(true)
            return StatusEntry(
                date: .now,
                summary: summary,
                printers: printers,
                message: nil,
                vpnConnected: true,
                fromCache: false
            )
        } catch {
            let cached = cachedEntry(date: .now, message: nil)
            let hint: String
            if AppGroup.isVpnConnected {
                hint = "Nepodařilo se obnovit · cache"
            } else {
                hint = "Zapněte WireGuard v app (nechte zapnutý)"
            }
            if cached.summary == nil && cached.printers.isEmpty {
                return StatusEntry(
                    date: .now,
                    summary: nil,
                    printers: [],
                    message: hint,
                    vpnConnected: AppGroup.isVpnConnected,
                    fromCache: true
                )
            }
            return StatusEntry(
                date: cached.date,
                summary: cached.summary,
                printers: cached.printers,
                message: hint,
                vpnConnected: AppGroup.isVpnConnected,
                fromCache: true
            )
        }
    }
}

struct StatusEntry: TimelineEntry {
    let date: Date
    let summary: SummaryDto?
    let printers: [PrinterListItemDto]
    let message: String?
    let vpnConnected: Bool
    let fromCache: Bool
}

struct TiskarnyWidget: Widget {
    let kind = "TiskarnyWidget"

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: kind, provider: Provider()) { entry in
            StatusWidgetView(entry: entry)
                .containerBackground(.fill.tertiary, for: .widget)
        }
        .configurationDisplayName("Tiskárny")
        .description("Obnovuje se push notifikací ze serveru (jako e-mail) a volitelně přes WireGuard.")
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

struct StatusWidgetView: View {
    let entry: StatusEntry

    private var problemPrinters: [PrinterListItemDto] {
        entry.printers
            .filter { ["error", "warning", "offline"].contains($0.status) }
            .prefix(3)
            .map { $0 }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Text("Tiskárny").font(.headline)
                Spacer(minLength: 4)
                Image(systemName: entry.vpnConnected ? "lock.shield.fill" : "lock.shield")
                    .font(.caption)
                    .foregroundStyle(entry.vpnConnected ? .green : .secondary)
            }

            if let summary = entry.summary {
                HStack {
                    Spacer(minLength: 0)
                    if summary.problemCount == 0 {
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(.green)
                    } else {
                        Text("\(summary.problemCount)")
                            .font(.headline.monospacedDigit())
                            .foregroundStyle(.red)
                    }
                }

                HStack(spacing: 10) {
                    Label("\(summary.errors)", systemImage: "xmark.octagon.fill")
                        .foregroundStyle(.red)
                    Label("\(summary.warnings)", systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(.orange)
                    Label("\(summary.offline)", systemImage: "wifi.slash")
                        .foregroundStyle(.purple)
                }
                .font(.caption)

                if !problemPrinters.isEmpty {
                    ForEach(problemPrinters) { printer in
                        Text("\(printer.name): \(printer.message)")
                            .font(.caption2)
                            .lineLimit(1)
                            .foregroundStyle(.secondary)
                    }
                } else {
                    Text("Vše v pořádku · \(summary.total) tiskáren")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }

                if let message = entry.message {
                    Text(message)
                        .font(.caption2)
                        .foregroundStyle(.secondary)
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
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }
}
