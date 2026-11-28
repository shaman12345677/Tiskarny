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
./generate-project.sh   # xcodegen + vazba WireGuardKit (nepoužívejte holé xcodegen generate)
open Tiskarny.xcodeproj
```

1. U všech targetů nastavte **Team**.
2. Capabilities: App Group + Packet Tunnel (app + `TiskarnyTunnel`).
3. Build na **fyzický iPhone** (simulátor Packet Tunnel skoro nefunguje).
4. Build skript *Build WireGuardGo* zkompiluje `libwg-go.a` (Go musí být v PATH).

## Použití

1. Na přihlášení: **1)** načtěte `.conf` (nebo Ruční nastavení) — app nabídne zapnutí VPN, **2)** zadejte URL serveru a heslo, **3)** Přihlásit.  
   Systémové VPN profily iOS jiné app nepředá. Konfiguraci lze později měnit v **Nastavení**.
2. Povolte systémový dialog VPN (profil „Tiskárny“).
3. Seznam tiskáren funguje i **offline ze cache** (poslední data + push). Detail a toner vyžadují WireGuard.
4. Přihlášení např. na `http://192.168.0.10:5080`.

Konfigurace je v Keychainu (App Group). `.conf` necommitujte.

Deep link: `tiskarny://printer/<uuid>`, `tiskarny://alerts` (push / widget).

## Widget + push (APNs)

Hlavní cesta: server při alertu pošle **Apple Push** → app zapíše **summary + problems** do App Group (plný seznam tiskáren se nepřepisuje) → widget se obnoví **bez WireGuard**. Tap na notifikaci / widget otevře tiskárnu nebo Události.

1. **App Store / běžný provoz:** server má zašifrovaný `apns.sealed` — v Nastavení jen zapněte push. V app se přihlaste a povolte notifikace.
2. **Vývoj bez balíčku:** v Apple Developer APNs Auth Key (.p8), na serveru **Ruční APNs**. V Xcode capability **Push Notifications**.
3. Token: `POST /api/devices` (vyžaduje VPN). App registraci opakuje při otevření a po připojení VPN.

Widget: small / medium / large. Stav VPN bere s TTL z tunnelu.

## Server

JSON API Tiskáren (Bearer po `POST /api/login`) — viz root `README.md`.
