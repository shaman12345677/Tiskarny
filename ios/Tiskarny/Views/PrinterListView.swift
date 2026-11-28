import SwiftUI

private enum PrinterFilter: String, CaseIterable, Identifiable {
    case all
    case problems

    var id: String { rawValue }

    var title: String {
        switch self {
        case .all: return "Vše"
        case .problems: return "Problémy"
        }
    }
}

struct PrinterListView: View {
    @EnvironmentObject private var session: SessionStore
    @EnvironmentObject private var router: NavigationRouter
    @ObservedObject private var vpn = VpnManager.shared
    @State private var filter: PrinterFilter = .all

    private var displayedPrinters: [PrinterListItemDto] {
        let base: [PrinterListItemDto]
        switch filter {
        case .all:
            base = session.printers
        case .problems:
            base = session.printers.filter { ["error", "warning", "offline"].contains($0.status) }
        }

        return base.sorted { a, b in
            let ra = Self.rank(a.status)
            let rb = Self.rank(b.status)
            if ra != rb { return ra < rb }
            return a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending
        }
    }

    var body: some View {
        NavigationStack(path: $router.printerPath) {
            List {
                if session.isStale {
                    Section {
                        Label(session.staleBannerText, systemImage: "icloud.slash")
                            .font(.footnote)
                            .foregroundStyle(.orange)
                    }
                }

                if let summary = session.summary {
                    Section {
                        HStack {
                            StatChip(title: "Chyby", value: summary.errors, color: .red) {
                                filter = .problems
                            }
                            StatChip(title: "Varování", value: summary.warnings, color: .orange) {
                                filter = .problems
                            }
                            StatChip(title: "Offline", value: summary.offline, color: .purple) {
                                filter = .problems
                            }
                        }
                        .listRowBackground(Color.clear)

                        if summary.total > 0 {
                            Text("Automatická kontrola \(summary.intervalText)"
                                 + (summary.paused > 0 ? " · pozastaveno: \(summary.paused)" : ""))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }

                        Picker("Filtr", selection: $filter) {
                            ForEach(PrinterFilter.allCases) { item in
                                Text(item.title).tag(item)
                            }
                        }
                        .pickerStyle(.segmented)
                    }
                }

                if let error = session.refreshError {
                    Section {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                        if !vpn.isConnected {
                            Text("Tip: potáhněte dolů po zapnutí WireGuard.")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }
                }

                Section {
                    if displayedPrinters.isEmpty && !session.isLoading {
                        ContentUnavailableView {
                            Label(emptyTitle, systemImage: emptySymbol)
                        } description: {
                            Text(emptyDescription)
                        }
                        .listRowBackground(Color.clear)
                    }
                    ForEach(displayedPrinters) { printer in
                        NavigationLink(value: printer.id) {
                            PrinterCard(printer: printer)
                        }
                        .listRowInsets(EdgeInsets(top: 8, leading: 16, bottom: 8, trailing: 16))
                    }
                }
            }
            .listStyle(.insetGrouped)
            .navigationTitle("Tiskárny")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    WireGuardToolbarButton()
                }
            }
            .navigationDestination(for: UUID.self) { id in
                PrinterDetailView(printerId: id)
            }
            .refreshable { await session.refreshAll() }
            .overlay {
                if session.printers.isEmpty && session.isLoading {
                    ProgressView()
                }
            }
            .task {
                await session.refreshAll()
            }
            .onChange(of: vpn.status) { _, status in
                if status == .connected {
                    Task { await session.refreshAll() }
                }
            }
        }
    }

    private var emptyTitle: String {
        if filter == .problems {
            return "Žádné problémy"
        }
        if session.printers.isEmpty {
            return "Zatím tu není žádná tiskárna"
        }
        return "Žádné tiskárny"
    }

    private var emptySymbol: String {
        filter == .problems ? "checkmark.circle" : "printer"
    }

    private var emptyDescription: String {
        if session.isStale {
            return "Zapněte WireGuard a potáhněte dolů pro obnovení."
        }
        if filter == .problems {
            return "Všechny sledované tiskárny jsou v pořádku."
        }
        if session.printers.isEmpty {
            return "Tiskárny se přidávají na webu serveru."
        }
        return "Zkuste potáhnout dolů pro obnovení."
    }

    private static func rank(_ status: String) -> Int {
        switch status {
        case "error": return 0
        case "warning": return 1
        case "offline": return 2
        case "printing", "warmup": return 3
        case "ready": return 4
        case "disabled": return 5
        default: return 6
        }
    }
}

private struct StatChip: View {
    let title: String
    let value: Int
    let color: Color
    var action: (() -> Void)?

    var body: some View {
        Button {
            action?()
        } label: {
            VStack(spacing: 4) {
                Text("\(value)").font(.title2.bold()).foregroundStyle(color)
                Text(title).font(.caption).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity)
        }
        .buttonStyle(.plain)
    }
}

private struct PrinterCard: View {
    let printer: PrinterListItemDto

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline, spacing: 8) {
                Text(printer.name)
                    .font(.headline)
                    .foregroundStyle(.primary)
                Spacer(minLength: 8)
                StatusBadge(status: printer.status, label: printer.statusLabel)
            }

            if !printer.metaLine.isEmpty {
                Text(printer.metaLine)
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }

            Text(printer.message)
                .font(.subheadline)
                .foregroundStyle(.primary)
                .fixedSize(horizontal: false, vertical: true)

            if let display = printer.display, !display.isEmpty {
                Text(display)
                    .font(.footnote.monospaced())
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(Color.secondary.opacity(0.12), in: RoundedRectangle(cornerRadius: 6))
            }

            if !printer.supplies.isEmpty {
                VStack(spacing: 6) {
                    ForEach(printer.supplies) { supply in
                        SupplyBarRow(supply: supply)
                    }
                }
                .padding(.top, 2)
            } else if let toner = printer.lowestTonerPercent {
                Text("Toner \(toner)%")
                    .font(.footnote.monospacedDigit())
                    .foregroundStyle(StatusStyle.tonerLevelColor(toner))
            }

            Text(printer.footerLine)
                .font(.caption)
                .foregroundStyle(.tertiary)
        }
        .padding(.vertical, 4)
        .accessibilityElement(children: .combine)
    }
}

private struct SupplyBarRow: View {
    let supply: SupplyDto

    private var ink: Color { StatusStyle.supplyColor(for: supply.color) }

    var body: some View {
        HStack(spacing: 8) {
            Circle()
                .fill(ink)
                .frame(width: 10, height: 10)
                .overlay(Circle().strokeBorder(Color.primary.opacity(0.2), lineWidth: 1))

            Text(supply.name)
                .font(.caption)
                .lineLimit(1)
                .frame(width: 72, alignment: .leading)

            GeometryReader { geo in
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(Color.secondary.opacity(0.15))
                    Capsule()
                        .fill(StatusStyle.tonerLevelColor(supply.percent ?? 100).opacity(0.85))
                        .frame(width: geo.size.width * CGFloat(max(0, min(100, supply.percent ?? 100))) / 100)
                }
            }
            .frame(height: 8)

            Text(supply.percent.map { "\($0) %" } ?? "—")
                .font(.caption.monospacedDigit())
                .foregroundStyle(StatusStyle.tonerLevelColor(supply.percent ?? 100))
                .frame(width: 40, alignment: .trailing)
        }
    }
}
