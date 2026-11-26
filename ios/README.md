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
