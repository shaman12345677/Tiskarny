import SwiftUI

struct PrinterListView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared

    var body: some View {
        NavigationStack {
            List {
                Section {
                    WireGuardToggleRow(vpn: vpn)
                }

                if let summary = session.summary {
                    Section {
                        HStack {
                            StatChip(title: "Chyby", value: summary.errors, color: .red)
                            StatChip(title: "Varování", value: summary.warnings, color: .orange)
                            StatChip(title: "Offline", value: summary.offline, color: .purple)
                        }
                        .listRowBackground(Color.clear)
                    }
                }

                if let error = session.errorMessage {
                    Section {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }
                }

                Section {
                    if session.printers.isEmpty && !session.isLoading {
                        Text("Žádné tiskárny. Zkuste potáhnout dolů pro obnovení.")
                            .foregroundStyle(.secondary)
                    }
                    ForEach(session.printers) { printer in
                        NavigationLink(value: printer.id) {
                            PrinterRow(printer: printer)
                        }
                    }
                }
            }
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
}

private struct StatChip: View {
    let title: String
    let value: Int
    let color: Color

    var body: some View {
        VStack(spacing: 4) {
            Text("\(value)").font(.title2.bold()).foregroundStyle(color)
            Text(title).font(.caption).foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity)
    }
}

private struct PrinterRow: View {
    let printer: PrinterListItemDto

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Circle()
                .fill(StatusStyle.color(for: printer.status))
                .frame(width: 10, height: 10)
                .padding(.top, 6)
            VStack(alignment: .leading, spacing: 4) {
                Text(printer.name).font(.headline)
                Text(printer.statusLabel).font(.subheadline).foregroundStyle(StatusStyle.color(for: printer.status))
                Text(printer.message)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            Spacer(minLength: 8)
            if let toner = printer.lowestTonerPercent {
                Text("\(toner)%")
                    .font(.subheadline.monospacedDigit())
                    .foregroundStyle(toner <= 5 ? .red : toner <= 15 ? .orange : .secondary)
            }
        }
        .padding(.vertical, 2)
    }
}
