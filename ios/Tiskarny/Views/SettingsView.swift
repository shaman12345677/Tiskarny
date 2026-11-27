import SwiftUI

struct SettingsView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared

    var body: some View {
        NavigationStack {
            Form {
                Section("Server") {
                    LabeledContent("URL", value: session.baseURLText)
                    if let version = session.summary?.appVersion {
                        LabeledContent("Verze serveru", value: version)
                    }
                    if let interval = session.summary?.intervalText {
                        LabeledContent("Kontrola", value: interval)
                    }
                }

                Section {
                    WireGuardImportSection(vpn: vpn)
                } header: {
                    Text("WireGuard")
                } footer: {
                    Text("Načíst .conf nebo Ruční nastavení. iOS jednou požádá o povolení VPN.")
                }

                Section {
                    Button("Obnovit data") {
                        Task { await session.refreshAll() }
                    }
                    Button("Odhlásit", role: .destructive) {
                        Task { await session.logout() }
                    }
                }

                if let error = session.errorMessage {
                    Section {
                        Text(error).foregroundStyle(.red)
                    }
                }
            }
            .navigationTitle("Nastavení")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    WireGuardToolbarButton()
                }
            }
            .task { await vpn.reload() }
        }
    }
}
