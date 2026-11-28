import SwiftUI

struct AlertsView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared

    private static let severityLabels: [String: String] = [
        "critical": "Kritické",
        "warning": "Varování",
        "info": "Info"
    ]

    var body: some View {
        NavigationStack {
            List {
                if session.isStale {
                    Section {
                        Label(session.staleBannerText, systemImage: "icloud.slash")
                            .font(.footnote)
                            .foregroundStyle(.orange)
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

                ForEach(session.alerts) { alert in
                    NavigationLink {
                        PrinterDetailView(printerId: alert.printerId)
                    } label: {
                        VStack(alignment: .leading, spacing: 6) {
                            HStack {
                                Text(alert.printerName).font(.headline)
                                Spacer()
                                Text(Self.severityLabels[alert.severity] ?? alert.severity)
                                    .font(.caption.weight(.semibold))
                                    .foregroundStyle(StatusStyle.severityColor(alert.severity))
                            }
                            Text(alert.message)
                            Text(alert.createdUtc.formatted(date: .abbreviated, time: .shortened))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                        .padding(.vertical, 2)
                        .opacity(alert.isRead ? 0.7 : 1)
                    }
                }
            }
            .navigationTitle("Události")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    WireGuardToolbarButton()
                }
            }
            .refreshable { await session.refreshAll() }
            .overlay {
                if session.isLoading && session.alerts.isEmpty {
                    ProgressView()
                } else if session.alerts.isEmpty && !session.isLoading {
                    ContentUnavailableView("Žádné události", systemImage: "bell.slash")
                }
            }
            .task {
                if session.alerts.isEmpty {
                    await session.refreshAll()
                }
            }
        }
    }
}
