# Tiskárny — iOS

Osobní SwiftUI app + widget. Data bere z JSON API serveru Tiskárny přes **WireGuard**.

## Příprava v Xcode

1. `cd ios && xcodegen generate`
2. Otevřete `Tiskarny.xcodeproj`.
3. U targetů **Tiskarny** a **TiskarnyWidget** nastavte svůj **Team**.
4. V [developer.apple.com](https://developer.apple.com) / Xcode Capabilities zapněte **App Groups** a vytvořte `group.cz.samek.tiskarny` (stejné ID je v entitlements).
5. Spusťte na iPhonu (WireGuard musí mít cestu na server, např. `http://192.168.x.x:5080`).

## Použití

1. Na serveru v Nastavení vyplňte Veřejnou adresu (URL přes VPN).
2. V app zadejte stejnou URL a heslo správce.
3. Na plochu přidejte widget **Tiskárny** (small/medium).

Widget si data obnovuje asi každých 30 minut a po otevření app. Bez WireGuardu se neaktualizuje.

## Zkratka „Wireguard“ (pro tlačítko v app)

Výchozí název v app je **`Wireguard`** (musí sedět přesně).

1. Na **iPhonu** ověřte, že v app **WireGuard** máte tunel (např. `skola wire`) a umíte ho zapnout ručně.
2. **Spoustovače** → zkratka **Wireguard** → akce **Nastavit VPN** → **Připojit** → vyberte ten samý tunel **znovu na iPhonu** (výběr z Macu někdy na telefonu nefunguje).
3. Spusťte zkratku přímo ve Spoustovačích — musí se zapnout VPN v horní liště.
4. Až to funguje ručně, tlačítko v Tiskárnách spustí tutéž zkratku.

Když zkratka „nic neudělá“: smažte akci VPN, přidejte ji znovu na iPhonu a vyberte tunel ze seznamu na telefonu.
