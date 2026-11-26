# Tiskárny — iOS (WireGuard vestavěný)

SwiftUI app + widget + **Packet Tunnel** (`TiskarnyTunnel`) s WireGuardKit. VPN se zapíná přepínačem přímo v app.

## Požadavky

- Xcode 16+, iOS 17+
- Go (`brew install go`)
- Apple Developer: **Network Extensions → Packet Tunnel**, **App Groups** `group.cz.samek.tiskarny`
- Bundle IDs: `cz.samek.tiskarny`, `cz.samek.tiskarny.widget`, `cz.samek.tiskarny.network`

WireGuardKit je vendornutý v `Vendor/wireguard-apple` (MIT, Upstream WireGuard).

## Generování projektu

```bash
cd ios
xcodegen generate
open Tiskarny.xcodeproj
```

1. U všech targetů nastavte **Team**.
2. Capabilities: App Group + Packet Tunnel (app + `TiskarnyTunnel`).
3. Build na **fyzický iPhone** (simulátor Packet Tunnel skoro nefunguje).
4. Build skript *Build WireGuardGo* zkompiluje `libwg-go.a` (Go musí být v PATH).

## Použití

1. **Nastavení → WireGuard**: vložte `.conf` (nebo načtěte soubor) → **Uložit konfiguraci**.
2. Povolte systémový dialog VPN.
3. Zapněte přepínač **WireGuard** (login / přehled / nastavení) — bez opuštění app.
4. Přihlaste se např. na `http://192.168.0.10:5080`.

Konfigurace je v Keychainu (App Group). `.conf` necommitujte.

## Server

JSON API Tiskáren (Bearer po `POST /api/login`) — viz root `README.md`.
