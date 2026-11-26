import SwiftUI

struct SettingsView: View {
    @EnvironmentObject private var session: SessionStore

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
                    Text("Stav tiskáren je dostupný jen když je zapnutý WireGuard (VPN do školní sítě). Widget se obnoví při otevření app a na pozadí.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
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
        }
    }
}
