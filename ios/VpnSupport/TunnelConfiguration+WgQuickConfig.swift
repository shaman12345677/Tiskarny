// SPDX-License-Identifier: MIT
// Copyright © 2018-2023 WireGuard LLC. All Rights Reserved.
// Adapted for Tiskarny (uses WireGuardKit).

import Foundation
import WireGuardKit

extension TunnelConfiguration {

    enum ParserState {
        case inInterfaceSection
        case inPeerSection
        case notInASection
    }

    enum ParseError: LocalizedError {
        case invalidLine(String.SubSequence)
        case noInterface
        case multipleInterfaces
        case interfaceHasNoPrivateKey
        case interfaceHasInvalidPrivateKey(String)
        case interfaceHasInvalidListenPort(String)
        case interfaceHasInvalidAddress(String)
        case interfaceHasInvalidDNS(String)
        case interfaceHasInvalidMTU(String)
        case interfaceHasUnrecognizedKey(String)
        case peerHasNoPublicKey
        case peerHasInvalidPublicKey(String)
        case peerHasInvalidPreSharedKey(String)
        case peerHasInvalidAllowedIP(String)
        case peerHasInvalidEndpoint(String)
        case peerHasInvalidPersistentKeepAlive(String)
        case peerHasInvalidTransferBytes(String)
        case peerHasInvalidLastHandshakeTime(String)
        case peerHasUnrecognizedKey(String)
        case multiplePeersWithSamePublicKey
        case multipleEntriesForKey(String)

        var errorDescription: String? {
            switch self {
            case .invalidLine(let line):
                return "Neplatný řádek v .conf: \(line)"
            case .noInterface:
                return "V .conf chybí sekce [Interface]."
            case .multipleInterfaces:
                return "V .conf je víc sekcí [Interface]."
            case .interfaceHasNoPrivateKey:
                return "V [Interface] chybí PrivateKey."
            case .interfaceHasInvalidPrivateKey:
                return "Neplatný PrivateKey v [Interface]."
            case .interfaceHasInvalidListenPort(let v):
                return "Neplatný ListenPort: \(v)"
            case .interfaceHasInvalidAddress(let v):
                return "Neplatná Address: \(v)"
            case .interfaceHasInvalidDNS(let v):
                return "Neplatné DNS: \(v)"
            case .interfaceHasInvalidMTU(let v):
                return "Neplatné MTU: \(v)"
            case .interfaceHasUnrecognizedKey(let k):
                return "Neznámý klíč v [Interface]: \(k)"
            case .peerHasNoPublicKey:
                return "V [Peer] chybí PublicKey."
            case .peerHasInvalidPublicKey:
                return "Neplatný PublicKey v [Peer]."
            case .peerHasInvalidPreSharedKey:
                return "Neplatný PresharedKey."
            case .peerHasInvalidAllowedIP(let v):
                return "Neplatné AllowedIPs: \(v)"
            case .peerHasInvalidEndpoint(let v):
                return "Neplatný Endpoint: \(v)"
            case .peerHasInvalidPersistentKeepAlive(let v):
                return "Neplatný PersistentKeepalive: \(v)"
            case .peerHasInvalidTransferBytes, .peerHasInvalidLastHandshakeTime:
                return "Neplatná runtime pole v [Peer]."
            case .peerHasUnrecognizedKey(let k):
                return "Neznámý klíč v [Peer]: \(k)"
            case .multiplePeersWithSamePublicKey:
                return "Víc peerů se stejným PublicKey."
            case .multipleEntriesForKey(let k):
                return "Klíč \(k) je v sekci víckrát."
            }
        }
    }

    /// Linux wg-quick / Amnezia / export klíče, které iOS tunnel nepoužije.
    private static let ignoredConfKeys: Set<String> = [
        "table", "preup", "postup", "predown", "postdown", "saveconfig",
        "jc", "jmin", "jmax", "s1", "s2", "h1", "h2", "h3", "h4",
        "i1", "i2", "i3", "i4", "i5",
        "junkpacketcount", "junkpacketminsize", "junkpacketmaxsize",
        "initpacketjunksize", "responsepacketjunksize",
        "initpacketmagicheader", "responsepacketmagicheader",
        "underloadpacketmagicheader", "transportpacketmagicheader"
    ]

    convenience init(fromWgQuickConfig wgQuickConfig: String, called name: String? = nil) throws {
        var interfaceConfiguration: InterfaceConfiguration?
        var peerConfigurations = [PeerConfiguration]()

        let normalized = Self.normalizeWgQuickConfig(wgQuickConfig)
        let lines = normalized.split(whereSeparator: \.isNewline)

        var parserState = ParserState.notInASection
        var attributes = [String: String]()

        for (lineIndex, line) in lines.enumerated() {
            var trimmedLine: String
            if let hash = line.range(of: "#") {
                trimmedLine = String(line[..<hash.lowerBound])
            } else if let semi = line.range(of: ";") {
                trimmedLine = String(line[..<semi.lowerBound])
            } else {
                trimmedLine = String(line)
            }

            trimmedLine = trimmedLine.trimmingCharacters(in: .whitespacesAndNewlines)
            let lowercasedLine = trimmedLine.lowercased()

            if !trimmedLine.isEmpty {
                if let equalsIndex = trimmedLine.firstIndex(of: "=") {
                    let keyWithCase = trimmedLine[..<equalsIndex].trimmingCharacters(in: .whitespacesAndNewlines)
                    let key = keyWithCase.lowercased()
                    let value = trimmedLine[trimmedLine.index(equalsIndex, offsetBy: 1)...].trimmingCharacters(in: .whitespacesAndNewlines)

                    let interfaceSectionKeys: Set<String> = ["privatekey", "listenport", "address", "dns", "mtu"]
                    let peerSectionKeys: Set<String> = ["publickey", "presharedkey", "allowedips", "endpoint", "persistentkeepalive"]
                    let allowed: Bool = {
                        if Self.ignoredConfKeys.contains(key) { return false }
                        switch parserState {
                        case .inInterfaceSection: return interfaceSectionKeys.contains(key)
                        case .inPeerSection: return peerSectionKeys.contains(key)
                        case .notInASection: return false
                        }
                    }()

                    if allowed {
                        let keysWithMultipleEntriesAllowed: Set<String> = ["address", "allowedips", "dns"]
                        if let presentValue = attributes[key] {
                            if keysWithMultipleEntriesAllowed.contains(key) {
                                attributes[key] = presentValue + "," + value
                            } else {
                                throw ParseError.multipleEntriesForKey(keyWithCase)
                            }
                        } else {
                            attributes[key] = value
                        }
                    }
                    // Neznámé / desktopové klíče (Table, PreUp, Name, …) tiše přeskočíme.
                } else if lowercasedLine != "[interface]" && lowercasedLine != "[peer]" {
                    // Volný text bez '=' (nadpis exportu apod.) přeskočíme.
                    continue
                }
            }

            let isLastLine = lineIndex == lines.count - 1

            if isLastLine || lowercasedLine == "[interface]" || lowercasedLine == "[peer]" {
                // Previous section has ended; process the attributes collected so far
                if parserState == .inInterfaceSection {
                    let interface = try TunnelConfiguration.collate(interfaceAttributes: attributes)
                    guard interfaceConfiguration == nil else { throw ParseError.multipleInterfaces }
                    interfaceConfiguration = interface
                } else if parserState == .inPeerSection {
                    let peer = try TunnelConfiguration.collate(peerAttributes: attributes)
                    peerConfigurations.append(peer)
                }
            }

            if lowercasedLine == "[interface]" {
                parserState = .inInterfaceSection
                attributes.removeAll()
            } else if lowercasedLine == "[peer]" {
                parserState = .inPeerSection
                attributes.removeAll()
            }
        }

        let peerPublicKeysArray = peerConfigurations.map { $0.publicKey }
        let peerPublicKeysSet = Set<PublicKey>(peerPublicKeysArray)
        if peerPublicKeysArray.count != peerPublicKeysSet.count {
            throw ParseError.multiplePeersWithSamePublicKey
        }

        if let interfaceConfiguration = interfaceConfiguration {
            self.init(name: name, interface: interfaceConfiguration, peers: peerConfigurations)
        } else {
            throw ParseError.noInterface
        }
    }

    /// Odstraní BOM a nulové byty z UTF-16 / špatného exportu.
    private static func normalizeWgQuickConfig(_ raw: String) -> String {
        var text = raw
        if text.hasPrefix("\u{FEFF}") {
            text.removeFirst()
        }
        text = text.replacingOccurrences(of: "\0", with: "")
        text = text.replacingOccurrences(of: "\r\n", with: "\n")
        text = text.replacingOccurrences(of: "\r", with: "\n")
        return text
    }

    func asWgQuickConfig() -> String {
        var output = "[Interface]\n"
        output.append("PrivateKey = \(interface.privateKey.base64Key)\n")
        if let listenPort = interface.listenPort {
            output.append("ListenPort = \(listenPort)\n")
        }
        if !interface.addresses.isEmpty {
            let addressString = interface.addresses.map { $0.stringRepresentation }.joined(separator: ", ")
            output.append("Address = \(addressString)\n")
        }
        if !interface.dns.isEmpty || !interface.dnsSearch.isEmpty {
            var dnsLine = interface.dns.map { $0.stringRepresentation }
            dnsLine.append(contentsOf: interface.dnsSearch)
            let dnsString = dnsLine.joined(separator: ", ")
            output.append("DNS = \(dnsString)\n")
        }
        if let mtu = interface.mtu {
            output.append("MTU = \(mtu)\n")
        }

        for peer in peers {
            output.append("\n[Peer]\n")
            output.append("PublicKey = \(peer.publicKey.base64Key)\n")
            if let preSharedKey = peer.preSharedKey?.base64Key {
                output.append("PresharedKey = \(preSharedKey)\n")
            }
            if !peer.allowedIPs.isEmpty {
                let allowedIPsString = peer.allowedIPs.map { $0.stringRepresentation }.joined(separator: ", ")
                output.append("AllowedIPs = \(allowedIPsString)\n")
            }
            if let endpoint = peer.endpoint {
                output.append("Endpoint = \(endpoint.stringRepresentation)\n")
            }
            if let persistentKeepAlive = peer.persistentKeepAlive {
                output.append("PersistentKeepalive = \(persistentKeepAlive)\n")
            }
        }

        return output
    }

    private static func collate(interfaceAttributes attributes: [String: String]) throws -> InterfaceConfiguration {
        guard let privateKeyString = attributes["privatekey"] else {
            throw ParseError.interfaceHasNoPrivateKey
        }
        guard let privateKey = PrivateKey(base64Key: privateKeyString) else {
            throw ParseError.interfaceHasInvalidPrivateKey(privateKeyString)
        }
        var interface = InterfaceConfiguration(privateKey: privateKey)
        if let listenPortString = attributes["listenport"] {
            guard let listenPort = UInt16(listenPortString) else {
                throw ParseError.interfaceHasInvalidListenPort(listenPortString)
            }
            interface.listenPort = listenPort
        }
        if let addressesString = attributes["address"] {
            var addresses = [IPAddressRange]()
            for addressString in addressesString.splitToArray(trimmingCharacters: .whitespacesAndNewlines) {
                guard let address = IPAddressRange(from: addressString) else {
                    throw ParseError.interfaceHasInvalidAddress(addressString)
                }
                addresses.append(address)
            }
            interface.addresses = addresses
        }
        if let dnsString = attributes["dns"] {
            var dnsServers = [DNSServer]()
            var dnsSearch = [String]()
            for dnsServerString in dnsString.splitToArray(trimmingCharacters: .whitespacesAndNewlines) {
                if let dnsServer = DNSServer(from: dnsServerString) {
                    dnsServers.append(dnsServer)
                } else {
                    dnsSearch.append(dnsServerString)
                }
            }
            interface.dns = dnsServers
            interface.dnsSearch = dnsSearch
        }
        if let mtuString = attributes["mtu"] {
            guard let mtu = UInt16(mtuString) else {
                throw ParseError.interfaceHasInvalidMTU(mtuString)
            }
            interface.mtu = mtu
        }
        return interface
    }

    private static func collate(peerAttributes attributes: [String: String]) throws -> PeerConfiguration {
        guard let publicKeyString = attributes["publickey"] else {
            throw ParseError.peerHasNoPublicKey
        }
        guard let publicKey = PublicKey(base64Key: publicKeyString) else {
            throw ParseError.peerHasInvalidPublicKey(publicKeyString)
        }
        var peer = PeerConfiguration(publicKey: publicKey)
        if let preSharedKeyString = attributes["presharedkey"] {
            guard let preSharedKey = PreSharedKey(base64Key: preSharedKeyString) else {
                throw ParseError.peerHasInvalidPreSharedKey(preSharedKeyString)
            }
            peer.preSharedKey = preSharedKey
        }
        if let allowedIPsString = attributes["allowedips"] {
            var allowedIPs = [IPAddressRange]()
            for allowedIPString in allowedIPsString.splitToArray(trimmingCharacters: .whitespacesAndNewlines) {
                guard let allowedIP = IPAddressRange(from: allowedIPString) else {
                    throw ParseError.peerHasInvalidAllowedIP(allowedIPString)
                }
                allowedIPs.append(allowedIP)
            }
            peer.allowedIPs = allowedIPs
        }
        if let endpointString = attributes["endpoint"] {
            guard let endpoint = Endpoint(from: endpointString) else {
                throw ParseError.peerHasInvalidEndpoint(endpointString)
            }
            peer.endpoint = endpoint
        }
        if let persistentKeepAliveString = attributes["persistentkeepalive"] {
            guard let persistentKeepAlive = UInt16(persistentKeepAliveString) else {
                throw ParseError.peerHasInvalidPersistentKeepAlive(persistentKeepAliveString)
            }
            peer.persistentKeepAlive = persistentKeepAlive
        }
        return peer
    }

}
