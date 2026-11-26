import Foundation
import NetworkExtension
import WireGuardKit

@MainActor
final class VpnManager: ObservableObject {
    static let shared = VpnManager()

    @Published private(set) var status: NEVPNStatus = .invalid
    @Published private(set) var hasConfiguration = false
    @Published var statusText = "VPN není nastavená"
    @Published var lastError: String?

    private var manager: NETunnelProviderManager?
    private var statusObserver: NSObjectProtocol?

    private init() {
        statusObserver = NotificationCenter.default.addObserver(
            forName: .NEVPNStatusDidChange,
            object: nil,
            queue: .main
        ) { [weak self] notice in
            Task { @MainActor in
                guard let self else { return }
                if let session = notice.object as? NEVPNConnection {
                    self.status = session.status
                    self.updateStatusText()
                }
            }
        }
        Task { await reload() }
    }

    deinit {
        if let statusObserver {
            NotificationCenter.default.removeObserver(statusObserver)
        }
    }

    var isConnected: Bool { status == .connected }
    var isBusy: Bool { status == .connecting || status == .reasserting || status == .disconnecting }

    func reload() async {
        do {
            let managers = try await Self.loadAll()
            manager = managers.first {
                ($0.protocolConfiguration as? NETunnelProviderProtocol)?.providerBundleIdentifier
                    == AppGroupConstants.tunnelBundleId
            }
            hasConfiguration = manager != nil
            status = manager?.connection.status ?? .invalid
            updateStatusText()
        } catch {
            lastError = error.localizedDescription
            hasConfiguration = false
            status = .invalid
            updateStatusText()
        }
    }

    func importConfiguration(_ raw: String, name: String = AppGroupConstants.tunnelDisplayName) async throws {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { throw VpnError.emptyConfig }
        _ = try TunnelConfiguration(fromWgQuickConfig: trimmed, called: name)

        guard let passwordRef = VpnKeychain.saveConfig(trimmed) else {
            throw VpnError.keychain
        }

        let proto = NETunnelProviderProtocol()
        proto.providerBundleIdentifier = AppGroupConstants.tunnelBundleId
        proto.serverAddress = name
        proto.passwordReference = passwordRef
        proto.providerConfiguration = [AppGroupConstants.wgQuickConfigKey: trimmed]

        let target = manager ?? NETunnelProviderManager()
        target.localizedDescription = name
        target.protocolConfiguration = proto
        target.isEnabled = true
        try await Self.save(target)
        try await Self.load(target)
        manager = target
        hasConfiguration = true
        status = target.connection.status
        lastError = nil
        updateStatusText()
    }

    func removeConfiguration() async throws {
        if let manager {
            try await Self.remove(manager)
        }
        VpnKeychain.deleteConfig()
        manager = nil
        hasConfiguration = false
        status = .invalid
        lastError = nil
        updateStatusText()
    }

    func setEnabled(_ enabled: Bool) async {
        lastError = nil
        guard let manager else {
            lastError = "Nejdřív naimportujte WireGuard .conf v Nastavení."
            return
        }
        do {
            try await Self.load(manager)
            if enabled {
                if !manager.isEnabled {
                    manager.isEnabled = true
                    try await Self.save(manager)
                    try await Self.load(manager)
                }
                try manager.connection.startVPNTunnel()
            } else {
                manager.connection.stopVPNTunnel()
            }
            status = manager.connection.status
            updateStatusText()
        } catch {
            lastError = error.localizedDescription
            updateStatusText()
        }
    }

    private func updateStatusText() {
        if !hasConfiguration {
            statusText = "VPN není nastavená"
            return
        }
        switch status {
        case .invalid: statusText = "Neplatná konfigurace"
        case .disconnected: statusText = "Odpojeno"
        case .connecting: statusText = "Připojuji…"
        case .connected: statusText = "Připojeno"
        case .reasserting: statusText = "Obnovuji…"
        case .disconnecting: statusText = "Odpojuji…"
        @unknown default: statusText = "Neznámý stav"
        }
    }

    private static func loadAll() async throws -> [NETunnelProviderManager] {
        try await withCheckedThrowingContinuation { cont in
            NETunnelProviderManager.loadAllFromPreferences { managers, error in
                if let error {
                    cont.resume(throwing: error)
                } else {
                    cont.resume(returning: managers ?? [])
                }
            }
        }
    }

    private static func save(_ manager: NETunnelProviderManager) async throws {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
            manager.saveToPreferences { error in
                if let error { cont.resume(throwing: error) }
                else { cont.resume() }
            }
        }
    }

    private static func load(_ manager: NETunnelProviderManager) async throws {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
            manager.loadFromPreferences { error in
                if let error { cont.resume(throwing: error) }
                else { cont.resume() }
            }
        }
    }

    private static func remove(_ manager: NETunnelProviderManager) async throws {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
            manager.removeFromPreferences { error in
                if let error { cont.resume(throwing: error) }
                else { cont.resume() }
            }
        }
    }
}

enum VpnError: LocalizedError {
    case emptyConfig
    case keychain

    var errorDescription: String? {
        switch self {
        case .emptyConfig: return "Vložte obsah WireGuard .conf souboru."
        case .keychain: return "Nepodařilo se uložit konfiguraci do Keychainu."
        }
    }
}
