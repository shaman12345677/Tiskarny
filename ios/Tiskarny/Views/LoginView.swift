import SwiftUI

struct LoginView: View {
    @EnvironmentObject private var session: SessionStore
    @State private var password = ""
    @State private var wireGuardHint: String?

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
                    Text("Použijte adresu dostupnou přes WireGuard, např. http://192.168.1.10:5080")
                }

                Section {
                    Button {
                        WireGuardLauncher.open { wireGuardHint = $0 }
                    } label: {
                        Label("Zapnout WireGuard", systemImage: "lock.shield")
                    }
                    if let wireGuardHint {
                        Text(wireGuardHint)
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                    }
                } footer: {
                    Text("Tlačítko spustí Spoustovač „\(WireGuardLauncher.shortcutName)“. Název musí sedět přesně. Když zkratka na iPhonu VPN nepřipojí, otevřete ji ve Spoustovačích a u akce VPN znovu vyberte tunel (musí existovat v app WireGuard na telefonu).")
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
        }
    }
}
