import SwiftUI
import UniformTypeIdentifiers

struct SettingsView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared
    @State private var confText = ""
    @State private var importMessage: String?
    @State private var isImportingFile = false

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
                    WireGuardToggleRow(vpn: vpn)

                    TextEditor(text: $confText)
                        .frame(minHeight: 120)
                        .font(.system(.footnote, design: .monospaced))
                        .autocorrectionDisabled()
                        .textInputAutocapitalization(.never)

                    Button("Uložit konfiguraci") {
                        Task { await saveConfig() }
                    }
                    .disabled(confText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

                    Button("Načíst .conf soubor") {
                        isImportingFile = true
                    }

                    if vpn.hasConfiguration {
                        Button("Odstranit VPN konfiguraci", role: .destructive) {
                            Task {
                                try? await vpn.removeConfiguration()
                                confText = ""
                                importMessage = "Konfigurace odstraněna."
                            }
                        }
                    }

                    if let importMessage {
                        Text(importMessage)
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                    }
                } header: {
                    Text("WireGuard")
                } footer: {
                    Text("Vložte obsah wg-quick .conf (např. ze školního WireGuard profilu). Uloží se do Keychainu a iOS jednou požádá o povolení VPN.")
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
            .fileImporter(
                isPresented: $isImportingFile,
                allowedContentTypes: [.plainText, .data],
                allowsMultipleSelection: false
            ) { result in
                switch result {
                case .success(let urls):
                    guard let url = urls.first else { return }
                    guard url.startAccessingSecurityScopedResource() else { return }
                    defer { url.stopAccessingSecurityScopedResource() }
                    if let text = try? String(contentsOf: url, encoding: .utf8) {
                        confText = text
                    }
                case .failure(let error):
                    importMessage = error.localizedDescription
                }
            }
            .task {
                if let stored = VpnKeychain.loadConfig() {
                    confText = stored
                }
            }
        }
    }

    private func saveConfig() async {
        do {
            try await vpn.importConfiguration(confText)
            importMessage = "Konfigurace uložená. Zapněte přepínač WireGuard."
        } catch {
            importMessage = error.localizedDescription
        }
    }
}
