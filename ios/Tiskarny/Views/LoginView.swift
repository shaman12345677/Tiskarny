import SwiftUI

struct LoginView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared
    @State private var password = ""

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Adresa serveru", text: $session.baseURLText)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .keyboardType(.URL)
                    SecureField("Heslo správce", text: $password)
                } footer: {
                    Text("Přes WireGuard, včetně http:// — např. http://192.168.0.10:5080. Po prvním přihlášení povolte přístup k lokální síti.")
                }

                Section {
                    WireGuardImportSection(vpn: vpn)
                } header: {
                    Text("WireGuard")
                } footer: {
                    Text("Načtěte exportovaný .conf, nebo použijte Ruční nastavení (klíče z WireGuard app).")
                }

                if let error = session.errorMessage {
                    Section {
                        Text(error).foregroundStyle(.red)
                    }
                }

                Section {
                    Button {
                        Task { await session.login(password: password) }
                    } label: {
                        if session.isLoading {
                            ProgressView()
                        } else {
                            Text("Přihlásit")
                        }
                    }
                    .disabled(session.isLoading || session.baseURLText.isEmpty || password.isEmpty)
                }
            }
            .navigationTitle("Tiskárny")
            .task { await vpn.reload() }
        }
    }
}
