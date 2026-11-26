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
                    TextField("Název Spoustovače", text: Binding(
                        get: { WireGuardLauncher.shortcutName },
                        set: { WireGuardLauncher.shortcutName = $0 }
                    ))
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    Button {
                        WireGuardLauncher.open()
                    } label: {
                        Label("Zapnout WireGuard", systemImage: "lock.shield")
                    }
                } header: {
                    Text("WireGuard")
                } footer: {
                    Text("Ve Spoustovači vytvořte zkratku se stejným názvem, která zapne váš WireGuard tunel. Bez ní se otevře Nastavení → VPN. Stav tiskáren funguje jen přes VPN.")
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
