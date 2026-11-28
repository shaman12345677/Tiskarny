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

1. Na přihlášení (nebo v Nastavení): **Načíst .conf** (export z WireGuard), nebo **Ruční nastavení** (klíče z Upravit v WireGuard app).  
   Systémové VPN profily iOS jiné app nepředá. Pod přepínačem se ukáže název tunelu.
2. Povolte systémový dialog VPN (profil „Tiskárny“).
3. Zapněte přepínač **WireGuard (Tiskárny)** — bez opuštění app.
4. Přihlaste se např. na `http://192.168.0.10:5080`.

Konfigurace je v Keychainu (App Group). `.conf` necommitujte.

## Widget + push (APNs)

Hlavní cesta: server při alertu (stejně jako e-mail) pošle **Apple Push** → app zapíše stav do App Group → widget se obnoví **bez WireGuard**.

1. **App Store / běžný provoz:** server má zašifrovaný `apns.sealed` — v Nastavení jen zapněte push. V app se přihlaste a povolte notifikace.
2. **Vývoj bez balíčku:** v Apple Developer APNs Auth Key (.p8), na serveru **Ruční APNs** (Key ID, Team ID, Bundle ID, .p8). V DB se .p8 ukládá zašifrovaně. V Xcode capability **Push Notifications**.
3. Token: `POST /api/devices`. Zkušební push v Nastavení.

Detail tiskárny v app dál potřebuje WireGuard. Widget / banner notifikace ne.

## Server

JSON API Tiskáren (Bearer po `POST /api/login`) — viz root `README.md`.
