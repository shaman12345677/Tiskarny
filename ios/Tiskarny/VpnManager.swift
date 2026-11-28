import Foundation
import NetworkExtension
import WidgetKit
import WireGuardKit

extension Notification.Name {
    static let tiskarnyVpnStatusChanged = Notification.Name("cz.samek.tiskarny.vpnStatusChanged")
}

@MainActor
final class VpnManager: ObservableObject {
    static let shared = VpnManager()

    @Published private(set) var status: NEVPNStatus = .invalid
    @Published private(set) var hasConfiguration = false
    @Published private(set) var tunnelName: String?
    @Published var statusText = "Vestavěný WireGuard není naimportovaný"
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
                    // Ignore status from other apps' tunnels (system WireGuard atd.)
                    guard session === self.manager?.connection else { return }
                    self.status = session.status
                    self.updateStatusText()
                    self.publishVpnStatusForWidget()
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

            // Systémové WireGuard profily z jiné app tady neuvidíme.
            // Když je .conf v Keychainu, ale VPN profil chybí (reinstall / nové signing), obnovíme ho.
            if manager == nil, let stored = VpnKeychain.loadConfig() {
                try await install(stored, name: AppGroupConstants.tunnelDisplayName)
                return
            }

            hasConfiguration = manager != nil
            tunnelName = manager?.localizedDescription
            status = manager?.connection.status ?? .invalid
            lastError = nil
            updateStatusText()
            publishVpnStatusForWidget()
        } catch {
            lastError = error.localizedDescription
            hasConfiguration = manager != nil || VpnKeychain.loadConfig() != nil
            tunnelName = manager?.localizedDescription
            status = manager?.connection.status ?? .invalid
            updateStatusText()
            publishVpnStatusForWidget()
        }
    }

    func importConfiguration(_ raw: String, name: String = AppGroupConstants.tunnelDisplayName) async throws {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { throw VpnError.emptyConfig }
        let tunnelName = name.trimmingCharacters(in: .whitespacesAndNewlines).nilIfEmpty
            ?? AppGroupConstants.tunnelDisplayName
        _ = try TunnelConfiguration(fromWgQuickConfig: trimmed, called: tunnelName)
        try await install(trimmed, name: tunnelName)
    }

    func removeConfiguration() async throws {
        if let manager {
            try await Self.remove(manager)
        }
        VpnKeychain.deleteConfig()
        manager = nil
        hasConfiguration = false
        tunnelName = nil
        status = .invalid
        lastError = nil
        updateStatusText()
    }

    func setEnabled(_ enabled: Bool) async {
        lastError = nil
        if manager == nil {
            await reload()
        }
        guard let manager else {
            lastError = "Naimportujte .conf do této app (systémové WireGuard profily tady nejdou ovládat)."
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
            publishVpnStatusForWidget()
        } catch {
            lastError = Self.friendlyError(error)
            updateStatusText()
            publishVpnStatusForWidget()
        }
    }

    private static func friendlyError(_ error: Error) -> String {
        let ns = error as NSError
        if ns.domain == NEVPNErrorDomain {
            switch ns.code {
            case NEVPNError.configurationInvalid.rawValue:
                return "VPN konfigurace je neplatná. Naimportujte .conf znovu."
            case NEVPNError.configurationDisabled.rawValue:
                return "VPN profil je vypnutý v Nastavení iOS."
            case NEVPNError.connectionFailed.rawValue:
                return "Připojení selhalo. Zkontrolujte .conf a síť."
            case NEVPNError.configurationStale.rawValue:
                return "VPN profil je zastaralý. Odstraňte konfiguraci a naimportujte znovu."
            case NEVPNError.configurationReadWriteFailed.rawValue:
                return "iOS nepovolil uložení VPN profilu. Potvrďte dialog oprávnění."
            default:
                break
            }
        }
        let text = error.localizedDescription
        if text.localizedCaseInsensitiveContains("permission") || text.localizedCaseInsensitiveContains("denied") {
            return "VPN nebylo povoleno. V Nastavení iOS povolte VPN pro Tiskárny."
        }
        return text
    }

    private func publishVpnStatusForWidget() {
        let connected = status == .connected
        AppGroup.setVpnConnected(connected)
        WidgetCenter.shared.reloadAllTimelines()
        NotificationCenter.default.post(
            name: .tiskarnyVpnStatusChanged,
            object: nil,
            userInfo: ["connected": connected]
        )
    }

    private func install(_ trimmed: String, name: String) async throws {
        let passwordRef = try VpnKeychain.saveConfig(trimmed)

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
        tunnelName = name
        status = target.connection.status
        lastError = nil
        updateStatusText()
    }

    private func updateStatusText() {
        if !hasConfiguration {
            statusText = "Není nastavený"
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

    var errorDescription: String? {
        switch self {
        case .emptyConfig: return "Vložte obsah WireGuard .conf souboru."
        }
    }
}

private extension String {
    var nilIfEmpty: String? {
        let t = trimmingCharacters(in: .whitespacesAndNewlines)
        return t.isEmpty ? nil : t
    }
}
