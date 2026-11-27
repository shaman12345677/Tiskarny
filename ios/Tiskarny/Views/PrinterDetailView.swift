import SwiftUI

struct PrinterDetailView: View {
    @EnvironmentObject private var session: SessionStore
    let printerId: UUID

    @State private var detail: PrinterDetailDto?
    @State private var error: String?
    @State private var loading = true

    var body: some View {
        Group {
            if let detail {
                List {
                    Section("Stav") {
                        LabeledContent("Stav", value: detail.statusLabel)
                        Text(detail.message)
                        if let location = detail.location, !location.isEmpty {
                            LabeledContent("Umístění", value: location)
                        }
                        LabeledContent("Host", value: detail.host)
                        if let model = detail.model {
                            LabeledContent("Model", value: model)
                        }
                    }

                    if !detail.supplies.isEmpty {
                        Section("Spotřební materiál") {
                            ForEach(detail.supplies) { supply in
                                SupplyRow(supply: supply)
                            }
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
        }
    }
}

private struct SupplyRow: View {
    let supply: SupplyDto

    private var ink: Color { StatusStyle.supplyColor(for: supply.color) }

    var body: some View {
        HStack(spacing: 12) {
            ZStack {
                Circle()
                    .fill(ink)
                    .frame(width: 14, height: 14)
                // žlutá / bílá na světlém pozadí potřebuje okraj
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
        .accessibilityElement(children: .combine)
        .accessibilityLabel("\(supply.name), \(supply.percent.map { "\($0) procent" } ?? "neznámá úroveň")")
    }
}
