import SwiftUI

struct LoginView: View {
    @EnvironmentObject private var session: SessionStore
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
                    Text("Použijte adresu dostupnou přes WireGuard, např. http://192.168.1.10:5080")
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
