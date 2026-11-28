import SwiftUI
import UniformTypeIdentifiers

struct WireGuardToggleRow: View {
    @ObservedObject var vpn: VpnManager = .shared

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .center, spacing: 12) {
                Image(systemName: vpn.isConnected ? "lock.shield.fill" : "lock.shield")
                    .foregroundStyle(vpn.isConnected ? .green : .secondary)
                VStack(alignment: .leading, spacing: 2) {
                    Text("WireGuard")
                    Text(vpn.hasConfiguration ? vpn.statusText : "Není nastavený")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    if let name = vpn.tunnelName, vpn.hasConfiguration {
                        Text(name)
                            .font(.caption2)
                            .foregroundStyle(.tertiary)
                    }
                }
                Spacer(minLength: 8)
                Toggle("", isOn: Binding(
                    get: { vpn.isConnected || vpn.status == .connecting },
                    set: { enabled in
                        Task { await vpn.setEnabled(enabled) }
                    }
                ))
                .labelsHidden()
                .disabled(!vpn.hasConfiguration || vpn.isBusy)
            }
            if let error = vpn.lastError {
                Text(error)
                    .font(.caption)
                    .foregroundStyle(.red)
            }
        }
    }
}

/// Import .conf / ruční nastavení — bez výpisu obsahu konfigurace.
struct WireGuardImportSection: View {
    @ObservedObject var vpn: VpnManager = .shared
    var autoConnectAfterImport = false
    @State private var importMessage: String?
    @State private var importFailed = false
    @State private var isImportingFile = false
    @State private var showKeysForm = false
    @State private var isSaving = false

    private static var confTypes: [UTType] {
        var types: [UTType] = [.plainText, .text, .data, .item, .content]
        if let conf = UTType(filenameExtension: "conf") {
            types.insert(conf, at: 0)
        }
        return types
    }

    var body: some View {
        Group {
            WireGuardToggleRow(vpn: vpn)

            Button("Načíst .conf") {
                isImportingFile = true
            }
            .disabled(isSaving)

            Button("Ruční nastavení") {
                showKeysForm = true
            }
            .disabled(isSaving)

            if vpn.hasConfiguration {
                Button("Odstranit konfiguraci", role: .destructive) {
                    Task {
                        try? await vpn.removeConfiguration()
                        importMessage = nil
                        importFailed = false
                    }
                }
            }

            if isSaving {
                ProgressView("Ukládám…")
            }

            if let importMessage {
                Text(importMessage)
                    .font(.footnote)
                    .foregroundStyle(importFailed ? .red : .secondary)
            }
        }
        .fileImporter(
            isPresented: $isImportingFile,
            allowedContentTypes: Self.confTypes,
            allowsMultipleSelection: false
        ) { result in
            switch result {
            case .success(let urls):
                guard let url = urls.first else { return }
                // Scope musí zůstat aktivní po celou dobu čtení (ne v defer před Task).
                Task { await importFile(url: url) }
            case .failure(let error):
                importMessage = error.localizedDescription
                importFailed = true
            }
        }
        .sheet(isPresented: $showKeysForm) {
            WireGuardKeysForm { conf, name in
                Task { await save(conf: conf, name: name) }
            }
        }
    }

    private func importFile(url: URL) async {
        isSaving = true
        defer { isSaving = false }
        do {
            let text = try ConfFileReader.read(url: url)
            let name = url.deletingPathExtension().lastPathComponent
            try await vpn.importConfiguration(text, name: name)
            importMessage = "Uloženo: \(name)"
            importFailed = false
            if autoConnectAfterImport {
                await vpn.setEnabled(true)
            }
        } catch {
            importMessage = error.localizedDescription
            importFailed = true
        }
    }

    private func save(conf: String, name: String) async {
        isSaving = true
        defer { isSaving = false }
        do {
            try await vpn.importConfiguration(conf, name: name)
            importMessage = "Uloženo: \(name)"
            importFailed = false
            if autoConnectAfterImport {
                await vpn.setEnabled(true)
            }
        } catch {
            importMessage = error.localizedDescription
            importFailed = true
        }
    }
}

/// Mimo MainActor — security-scoped čtení z fileImporter.
private enum ConfFileReader {
    enum ReadError: LocalizedError {
        case empty
        case encoding
        case permission

        var errorDescription: String? {
            switch self {
            case .empty: return "Soubor .conf je prázdný."
            case .encoding: return "Soubor .conf nejde přečíst (kódování)."
            case .permission: return "Soubor .conf nelze otevřít (oprávnění). Zkuste soubor uložit do Files → Na iPhonu, nebo Ruční nastavení."
            }
        }
    }

    static func read(url: URL) throws -> String {
        let accessed = url.startAccessingSecurityScopedResource()
        defer {
            if accessed {
                url.stopAccessingSecurityScopedResource()
            }
        }

        let data = try coordinatedRead(url: url)
        guard let text = decode(data) else { throw ReadError.encoding }
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { throw ReadError.empty }
        return text
    }

    private static func coordinatedRead(url: URL) throws -> Data {
        var coordError: NSError?
        var readError: Error?
        var data: Data?
        let coordinator = NSFileCoordinator()
        coordinator.coordinate(readingItemAt: url, options: [.withoutChanges], error: &coordError) { readURL in
            do {
                let tmp = FileManager.default.temporaryDirectory
                    .appendingPathComponent(UUID().uuidString)
                    .appendingPathExtension(readURL.pathExtension.isEmpty ? "conf" : readURL.pathExtension)
                try FileManager.default.copyItem(at: readURL, to: tmp)
                defer { try? FileManager.default.removeItem(at: tmp) }
                data = try Data(contentsOf: tmp)
            } catch {
                do {
                    data = try Data(contentsOf: readURL)
                } catch {
                    readError = error
                }
            }
        }
        if let coordError { throw coordError }
        if let readError { throw readError }
        guard let data else { throw ReadError.permission }
        return data
    }

    private static func decode(_ data: Data) -> String? {
        if data.starts(with: [0xFF, 0xFE]) || data.starts(with: [0xFE, 0xFF]) {
            return String(data: data, encoding: .utf16)
        }
        if data.starts(with: [0xEF, 0xBB, 0xBF]), let s = String(data: data, encoding: .utf8) {
            return String(s.dropFirst())
        }
        if let s = String(data: data, encoding: .utf8) { return s }
        if let s = String(data: data, encoding: .utf16) { return s }
        if let s = String(data: data, encoding: .isoLatin1) { return s }
        return nil
    }
}

struct WireGuardKeysForm: View {
    @Environment(\.dismiss) private var dismiss
    var onSave: (_ conf: String, _ name: String) -> Void

    @State private var tunnelName = AppGroupConstants.tunnelDisplayName
    @State private var privateKey = ""
    @State private var address = ""
    @State private var dns = ""
    @State private var peerPublicKey = ""
    @State private var presharedKey = ""
    @State private var endpoint = ""
    @State private var allowedIPs = "0.0.0.0/0, ::/0"
    @State private var keepalive = "25"
    @State private var formError: String?

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Text("Ve WireGuard app → tunel → Upravit. Hodnoty zkopírujte sem.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }

                Section("Tunel") {
                    field("Název", text: $tunnelName, prompt: "např. škola")
                }

                Section("Interface") {
                    field("PrivateKey", text: $privateKey)
                    field("Address", text: $address, prompt: "10.x.x.x/32")
                    field("DNS", text: $dns, prompt: "volitelné")
                }

                Section("Peer") {
                    field("PublicKey", text: $peerPublicKey)
                    field("PresharedKey", text: $presharedKey, prompt: "volitelné")
                    field("Endpoint", text: $endpoint, prompt: "host:51820")
                    field("AllowedIPs", text: $allowedIPs)
                    field("PersistentKeepalive", text: $keepalive, prompt: "25")
                }

                if let formError {
                    Section {
                        Text(formError).foregroundStyle(.red)
                    }
                }
            }
            .navigationTitle("Ruční nastavení")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Zrušit") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Uložit") { buildAndSave() }
                }
            }
        }
    }

    private func field(_ title: String, text: Binding<String>, prompt: String = "") -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.caption).foregroundStyle(.secondary)
            TextField(prompt.isEmpty ? title : prompt, text: text)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .font(.system(.body, design: .monospaced))
        }
    }

    private func buildAndSave() {
        let pk = privateKey.trimmingCharacters(in: .whitespacesAndNewlines)
        let addr = address.trimmingCharacters(in: .whitespacesAndNewlines)
        let peer = peerPublicKey.trimmingCharacters(in: .whitespacesAndNewlines)
        let ep = endpoint.trimmingCharacters(in: .whitespacesAndNewlines)
        let allowed = allowedIPs.trimmingCharacters(in: .whitespacesAndNewlines)
        let name = tunnelName.trimmingCharacters(in: .whitespacesAndNewlines)

        guard !pk.isEmpty, !addr.isEmpty, !peer.isEmpty, !ep.isEmpty, !allowed.isEmpty else {
            formError = "Vyplňte PrivateKey, Address, PublicKey, Endpoint a AllowedIPs."
            return
        }
        guard !name.isEmpty else {
            formError = "Zadejte název tunelu."
            return
        }

        var lines = [
            "[Interface]",
            "PrivateKey = \(pk)",
            "Address = \(addr)"
        ]
        let dnsValue = dns.trimmingCharacters(in: .whitespacesAndNewlines)
        if !dnsValue.isEmpty {
            lines.append("DNS = \(dnsValue)")
        }
        lines.append("")
        lines.append("[Peer]")
        lines.append("PublicKey = \(peer)")
        let psk = presharedKey.trimmingCharacters(in: .whitespacesAndNewlines)
        if !psk.isEmpty {
            lines.append("PresharedKey = \(psk)")
        }
        lines.append("AllowedIPs = \(allowed)")
        lines.append("Endpoint = \(ep)")
        let ka = keepalive.trimmingCharacters(in: .whitespacesAndNewlines)
        if !ka.isEmpty {
            lines.append("PersistentKeepalive = \(ka)")
        }

        onSave(lines.joined(separator: "\n"), name)
        dismiss()
    }
}

struct WireGuardToolbarButton: View {
    @ObservedObject var vpn: VpnManager = .shared

    var body: some View {
        Button {
            Task { await vpn.setEnabled(!vpn.isConnected) }
        } label: {
            Image(systemName: vpn.isConnected ? "lock.shield.fill" : "lock.shield")
                .foregroundStyle(vpn.isConnected ? .green : .primary)
        }
        .disabled(!vpn.hasConfiguration || vpn.isBusy)
        .accessibilityLabel(vpn.isConnected ? "Odpojit WireGuard" : "Zapnout WireGuard")
    }
}
