// SPDX-License-Identifier: MIT
// Portions adapted from WireGuard LLC PacketTunnelProvider.

import Foundation
import NetworkExtension
import os
import WidgetKit
import WireGuardKit

enum PacketTunnelProviderError: String, Error {
    case savedProtocolConfigurationIsInvalid
    case couldNotStartBackend
}

class PacketTunnelProvider: NEPacketTunnelProvider {
    private let log = Logger(subsystem: "cz.samek.tiskarny.network", category: "tunnel")

    private lazy var adapter: WireGuardAdapter = {
        WireGuardAdapter(with: self) { [weak self] level, message in
            switch level {
            case .verbose:
                self?.log.debug("\(message, privacy: .public)")
            case .error:
                self?.log.error("\(message, privacy: .public)")
            }
        }
    }()

    override func startTunnel(options: [String: NSObject]?, completionHandler: @escaping (Error?) -> Void) {
        guard let proto = protocolConfiguration as? NETunnelProviderProtocol,
              let configText = Self.configText(from: proto) else {
            completionHandler(PacketTunnelProviderError.savedProtocolConfigurationIsInvalid)
            return
        }

        let configuration: TunnelConfiguration
        do {
            configuration = try TunnelConfiguration(fromWgQuickConfig: configText, called: AppGroupConstants.tunnelDisplayName)
        } catch {
            log.error("Invalid config: \(error.localizedDescription, privacy: .public)")
            completionHandler(PacketTunnelProviderError.savedProtocolConfigurationIsInvalid)
            return
        }

        adapter.start(tunnelConfiguration: configuration) { [weak self] adapterError in
            guard let self else { return }
            if let adapterError {
                self.log.error("Start failed: \(String(describing: adapterError), privacy: .public)")
                AppGroupConstants.setVpnConnected(false)
                completionHandler(adapterError)
                return
            }
            AppGroupConstants.setVpnConnected(true)
            WidgetCenter.shared.reloadAllTimelines()
            self.log.info("Tunnel up \(self.adapter.interfaceName ?? "?", privacy: .public)")
            completionHandler(nil)
        }
    }

    override func stopTunnel(with reason: NEProviderStopReason, completionHandler: @escaping () -> Void) {
        adapter.stop { _ in
            AppGroupConstants.setVpnConnected(false)
            WidgetCenter.shared.reloadAllTimelines()
            completionHandler()
        }
    }

    private static func configText(from proto: NETunnelProviderProtocol) -> String? {
        if let ref = proto.passwordReference, let text = VpnKeychain.load(persistentRef: ref) {
            return text
        }
        if let text = proto.providerConfiguration?[AppGroupConstants.wgQuickConfigKey] as? String, !text.isEmpty {
            return text
        }
        return VpnKeychain.loadConfig()
    }
}
