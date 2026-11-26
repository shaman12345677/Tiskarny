import SwiftUI

struct WireGuardToggleRow: View {
    @ObservedObject var vpn: VpnManager = .shared

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Toggle(isOn: Binding(
                get: { vpn.isConnected || vpn.status == .connecting },
                set: { enabled in
                    Task { await vpn.setEnabled(enabled) }
                }
            )) {
                Label("WireGuard", systemImage: "lock.shield")
            }
            .disabled(!vpn.hasConfiguration || vpn.isBusy)

            Text(vpn.statusText)
                .font(.caption)
                .foregroundStyle(.secondary)

            if let error = vpn.lastError {
                Text(error)
                    .font(.caption)
                    .foregroundStyle(.red)
            }

            if !vpn.hasConfiguration {
                Text("V Nastavení naimportujte .conf soubor.")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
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

struct ConnectionProblemBanner: View {
    @EnvironmentObject private var session: SessionStore
    @ObservedObject private var vpn: VpnManager = .shared

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label(session.errorMessage ?? "Nelze spojit se serverem.", systemImage: "wifi.exclamationmark")
                .font(.subheadline.weight(.semibold))

            Text("Zapněte WireGuard a obnovte data.")
                .font(.footnote)
                .foregroundStyle(.secondary)

            HStack {
                Button {
                    Task { await vpn.setEnabled(true) }
                } label: {
                    Label(vpn.isConnected ? "VPN běží" : "Zapnout WireGuard", systemImage: "lock.shield")
                }
                .buttonStyle(.borderedProminent)
                .disabled(!vpn.hasConfiguration || vpn.isBusy || vpn.isConnected)

                Button("Obnovit") {
                    Task { await session.refreshAll() }
                }
                .buttonStyle(.bordered)
            }

            Text(vpn.statusText)
                .font(.caption)
                .foregroundStyle(.secondary)
        }
        .padding(.vertical, 4)
    }
}
