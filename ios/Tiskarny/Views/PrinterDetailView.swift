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
                                HStack {
                                    Text(supply.name)
                                    Spacer()
                                    if let percent = supply.percent {
                                        Text("\(percent)%")
                                            .foregroundStyle(percent <= 5 ? .red : percent <= 15 ? .orange : .primary)
                                    } else {
                                        Text("—").foregroundStyle(.secondary)
                                    }
                                }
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
