import SwiftUI

struct PrinterDetailView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared
    let printerId: UUID

    @State private var detail: PrinterDetailDto?
    @State private var error: String?
    @State private var loading = true

    private var cached: PrinterListItemDto? {
        session.cachedListItem(id: printerId)
    }

    var body: some View {
        Group {
            if let detail {
                List {
                    Section("Stav") {
                        HStack {
                            StatusBadge(status: detail.status, label: detail.statusLabel)
                            Spacer()
                        }
                        Text(detail.message)
                        if let location = detail.location, !location.isEmpty {
                            LabeledContent("Umístění", value: location)
                        }
                        LabeledContent("Host", value: detail.host)
                        if let model = detail.model {
                            LabeledContent("Model", value: model)
                        }
                        if let serial = detail.serial, !serial.isEmpty {
                            LabeledContent("Sériové číslo", value: serial)
                        }
                        if let display = detail.display, !display.isEmpty {
                            LabeledContent("Displej", value: display)
                        }
                        if let poll = detail.lastPollUtc {
                            LabeledContent("Poslední kontrola", value: poll.formatted(date: .abbreviated, time: .shortened))
                        }
                        if !detail.enabled {
                            Text("Sledování je vypnuté")
                                .foregroundStyle(.secondary)
                        }
                    }

                    if !detail.supplies.isEmpty {
                        Section("Spotřební materiál") {
                            ForEach(detail.supplies) { supply in
                                SupplyRow(supply: supply)
                            }
                        }
                    } else {
                        Section("Spotřební materiál") {
                            Text("Žádné údaje o toneru.")
                                .foregroundStyle(.secondary)
                        }
                    }

                    if detail.pageCount != nil || detail.pageCountMono != nil {
                        Section("Strany") {
                            if let total = detail.pageCount {
                                LabeledContent("Celkem", value: "\(total)")
                            }
                            if let mono = detail.pageCountMono {
                                LabeledContent("Černobílé", value: "\(mono)")
                            }
                            if let color = detail.pageCountColor {
                                LabeledContent("Barevné", value: "\(color)")
                            }
                        }
                    }

                    if !detail.recentAlerts.isEmpty {
                        Section("Poslední události") {
                            ForEach(detail.recentAlerts) { alert in
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(alert.message)
                                    Text(alert.createdUtc.formatted(date: .abbreviated, time: .shortened))
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                }
                            }
                        }
                    }
                }
                .navigationTitle(detail.name)
            } else if loading {
                ProgressView()
            } else if let cached {
                List {
                    Section {
                        HStack {
                            Circle()
                                .fill(StatusStyle.color(for: cached.status))
                                .frame(width: 10, height: 10)
                            Text(cached.statusLabel)
                                .foregroundStyle(StatusStyle.color(for: cached.status))
                        }
                        Text(cached.message)
                        if let toner = cached.lowestTonerPercent {
                            LabeledContent("Toner", value: "\(toner)%")
                        }
                    }
                    Section {
                        if !vpn.isConnected {
                            Button {
                                Task { await vpn.setEnabled(true) }
                            } label: {
                                Label("Zapnout WireGuard", systemImage: "lock.shield")
                            }
                            Text("Detail a toner vyžadují připojení k serveru.")
                                .font(.footnote)
                                .foregroundStyle(.secondary)
                        } else if let error {
                            Text(error).foregroundStyle(.red)
                            Button("Zkusit znovu") {
                                Task { await load() }
                            }
                        }
                    }
                }
                .navigationTitle(cached.name)
            } else if let error {
                ContentUnavailableView("Nejde načíst", systemImage: "wifi.exclamationmark", description: Text(error))
            }
        }
        .task { await load() }
        .refreshable { await load() }
    }

    private func load() async {
        loading = true
        error = nil
        defer { loading = false }
        do {
            detail = try await session.loadPrinter(id: printerId)
        } catch {
            self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            detail = nil
        }
    }
}

private struct SupplyRow: View {
    let supply: SupplyDto

    private var ink: Color { StatusStyle.supplyColor(for: supply.color) }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 12) {
                ZStack {
                    Circle()
                        .fill(ink)
                        .frame(width: 14, height: 14)
                    Circle()
                        .strokeBorder(Color.primary.opacity(0.2), lineWidth: 1)
                        .frame(width: 14, height: 14)
                }

                VStack(alignment: .leading, spacing: 2) {
                    Text(supply.name)
                    if !supply.color.isEmpty, supply.color.lowercased() != "other" {
                        Text(supply.color.capitalized)
                            .font(.caption2)
                            .foregroundStyle(ink)
                    }
                }

                Spacer(minLength: 8)

                if let percent = supply.percent {
                    Text("\(percent)%")
                        .font(.body.monospacedDigit())
                        .foregroundStyle(StatusStyle.tonerLevelColor(percent))
                } else {
                    Text("—").foregroundStyle(.secondary)
                }
            }

            if let percent = supply.percent {
                ProgressView(value: Double(percent), total: 100)
                    .tint(StatusStyle.tonerLevelColor(percent))
            }
        }
        .accessibilityElement(children: .combine)
        .accessibilityLabel("\(supply.name), \(supply.percent.map { "\($0) procent" } ?? "neznámá úroveň")")
    }
}
