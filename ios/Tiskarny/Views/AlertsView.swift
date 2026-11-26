import SwiftUI

struct AlertsView: View {
    @EnvironmentObject private var session: SessionStore

    var body: some View {
        NavigationStack {
            List(session.alerts) { alert in
                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text(alert.printerName).font(.headline)
                        Spacer()
                        Text(alert.severity.capitalized)
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(StatusStyle.severityColor(alert.severity))
                    }
                    Text(alert.message)
                    Text(alert.createdUtc.formatted(date: .abbreviated, time: .shortened))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                .padding(.vertical, 2)
            }
            .navigationTitle("Události")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    WireGuardToolbarButton()
                }
            }
            .refreshable { await session.refreshAll() }
            .overlay {
                if session.alerts.isEmpty && !session.isLoading {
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
