import SwiftUI

struct SettingsView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared
    @ObservedObject private var push = PushRegistration.shared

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
                    if let updated = session.lastUpdated {
                        LabeledContent(
                            "Data",
                            value: updated.formatted(date: .abbreviated, time: .shortened)
                                + (session.isStale ? " (cache)" : "")
                        )
                    }
                }

                Section {
                    WireGuardImportSection(vpn: vpn)
                } header: {
                    Text("WireGuard")
                } footer: {
                    Text("Konfigurace tunelu je tady. Na seznamu tiskáren stačí přepínač.")
                }

                Section {
                    LabeledContent("Stav", value: push.statusText)
                    if let pushError = push.lastError {
                        Text(pushError).foregroundStyle(.red).font(.footnote)
                    }
                    Button("Registrovat push znovu") {
                        Task {
                            await push.requestAuthorizationAndRegister()
                            await push.syncWithServerIfPossible()
                        }
                    }
                } header: {
                    Text("Push / widget")
                } footer: {
                    Text("Server uvidí iPhone až po přihlášení přes WireGuard a povolení notifikací. Registrace se zkusí znovu při každém otevření app.")
                }

                Section {
                    Button("Obnovit data") {
                        Task { await session.refreshAll() }
                    }
                    Button("Odhlásit", role: .destructive) {
                        Task { await session.logout() }
                    }
                }

                if let error = session.refreshError {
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
