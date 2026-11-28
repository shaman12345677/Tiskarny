import SwiftUI

struct LoginView: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn = VpnManager.shared
    @State private var password = ""

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Label("1 · WireGuard", systemImage: "lock.shield")
                        .font(.headline)
                    WireGuardImportSection(vpn: vpn, autoConnectAfterImport: true)
                } footer: {
                    Text("Nejdřív načtěte .conf (nebo Ruční nastavení) a zapněte VPN. Bez tunelu server neuvidíte.")
                }

                Section {
                    Label("2 · Server", systemImage: "server.rack")
                        .font(.headline)
                    TextField("Adresa serveru", text: $session.baseURLText)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .keyboardType(.URL)
                    SecureField("Heslo správce", text: $password)
                } footer: {
                    Text("Včetně http:// — např. http://192.168.0.10:5080. Po prvním přihlášení povolte přístup k lokální síti.")
                }

                if !vpn.isConnected && vpn.hasConfiguration {
                    Section {
                        Text("WireGuard ještě není připojený. Zapněte přepínač výše, pak se přihlaste.")
                            .font(.footnote)
                            .foregroundStyle(.orange)
                    }
                }

                if let error = session.loginError {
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
                            Text("3 · Přihlásit")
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
