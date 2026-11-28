# Sledování tiskáren

Aplikace pro Windows Server. Běží jako služba a v prohlížeči ukazuje stav síťových tiskáren: jestli tisknou, jakou hlásí chybu a kolik zbývá toneru. Když se stav zhorší, zapíše událost a volitelně pošle e-mail.

Tiskárny se čtou přes SNMP, verze 1 a 2c, standardní Printer-MIB. Funguje to u běžných síťových strojů (HP, Kyocera, Canon, Brother, Xerox, Ricoh, Epson, Lexmark, Konica Minolta, Sharp, OKI a dalších), pokud mají SNMP zapnuté.

## Sestavení

Na počítači s [.NET SDK 10](https://dotnet.microsoft.com/download):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\sestavit.ps1
```

Vznikne složka `publish` a zip `dist\Tiskarny-x.y.z-win-x64.zip`. Na serveru nemusí být nainstalovaný .NET.

## Instalace na server

1. Stáhněte zip z GitHub Releases (nebo použijte `dist` po sestavení).
2. Rozbalte ho na server.
3. V PowerShellu spuštěném jako správce:

```powershell
powershell -ExecutionPolicy Bypass -File .\instalace.ps1
```

Skript bere soubory ze stejné složky. Jiný port: `-Port 5088`.

Služba se jmenuje **Sledování tiskáren**, poslouchá na portu **5080** a po pádu se sama spustí znovu.

3. V prohlížeči otevřete `http://jmeno-serveru:5080`, nastavte heslo a přidejte tiskárny. Síť `/24` umí projít stránka Hledat. Větší než `/22` (1024 adres) ne.

Odinstalace:

```powershell
powershell -ExecutionPolicy Bypass -File .\odinstalace.ps1
```

Přidejte `-SmazatData`, pokud se má smazat i databáze v `C:\ProgramData\Tiskarny`. Jinak při další instalaci zůstanou tiskárny, heslo i historie.

## iOS app (WireGuard vestavěný)

Ve složce [`ios/`](ios/) je SwiftUI app, widget a **Packet Tunnel** s WireGuardKit. VPN se zapíná přepínačem v app (import `.conf` v Nastavení). Podrobnosti: [`ios/README.md`](ios/README.md).

API (Bearer token po `POST /api/login`):

- `GET /api/summary` — počty chyb / varování / offline
- `GET /api/printers` — seznam
- `GET /api/printers/{id}` — detail + toner + poslední události
- `GET /api/alerts` — feed událostí
- `POST /api/devices` — registrace APNs tokenu (widget push)
- `DELETE /api/devices` — odregistrace tokenu
- `POST /api/logout` — zneplatní token

Widget se obnovuje **APNs pushem** ze serveru (stejné alerty jako e-mail) — bez WireGuard. Pro App Store je APNs klíč **zašifrovaný** v `apns.sealed` — uživatel nic z Apple Developer nevyplňuje, stačí zapnout push a přihlásit iPhone.

## Report spotřeby stran

Stránka **Report** (`/report`) ukáže za zvolený měsíc vytištěné strany u všech tiskáren (čb / barevně / celkem). Lze **odeslat e-mailem** na zadané adresy (SMTP z Nastavení) nebo **Tisk / PDF** (v dialogu tisku „Uložit jako PDF“).

## Automatické aktualizace

Repo je **veřejné**. Služba jednou po startu a pak **jednou denně** zkontroluje [GitHub Releases](https://github.com/shaman12345677/Tiskarny/releases). Když najde novější verzi, stáhne zip, zastaví službu, nahradí soubory v `C:\Program Files\Tiskarny` a znovu ji spustí. Data v `C:\ProgramData\Tiskarny` se nemění. **Token není potřeba.**

V **Nastavení** stačí nechat zapnuté „Automaticky stahovat…“ (nebo vypnout). Tlačítko **Zkontrolovat aktualizaci** spustí kontrolu hned.

## App Store APNs (zašifrovaný klíč)

Před releasem pro veřejnost zavažte svůj `.p8` (soubor **nedávejte** do gitu):

```bash
dotnet run --project tools/SealApns -- \
  --key-id KEYID \
  --team-id TEAMID \
  --p8 /cesta/AuthKey_XXX.p8 \
  --out src/Tiskarny/Security/apns.sealed
```

Commitněte jen `apns.sealed`. SMTP heslo a ruční `.p8` v databázi se také ukládají zašifrovaně.

## Vydání nové verze

1. Zvyšte `<Version>` v `src\Tiskarny\Tiskarny.csproj` (např. `1.1.1`).
2. Commitněte změny.
3. Vytvořte a pushněte tag stejné verze:

```powershell
git tag v1.1.1
git push origin main
git push origin v1.1.1
```

GitHub Actions sestaví zip a založí Release. Servery s tokenem si verzi stáhnou samy.

## Co musí umět tiskárna

- Zapnuté SNMP, obvykle community `public`. Na HP je to v síťovém nastavení, u ostatních podobně.
- Ze serveru musí být dostupný UDP port 161 tiskárny. Web aplikace sám poslouchá jen TCP 5080.
- SNMPv3 tato verze nepodporuje. Když tiskárna umí jen v1, v údajích tiskárny vyberte SNMPv1. Hledání v síti zkouší jen v2c.

Hladina toneru se bere ze standardní tabulky spotřebního materiálu. Odpadní nádoba se hlídá obráceně: varování, když je skoro plná. Výchozí meze jsou 15 % (varování) a 5 % (kritické). Změna se projeví při další kontrole, výchozí interval je jedna minuta.

## E-mail

V nastavení vyplňte SMTP server, odesílatele a příjemce. Pošta odejde jen při novém varování nebo chybě, ne při každé kontrole. Zkušební tlačítko ověří, že server poštu přijímá.

U Google Workspace bez hesla aplikace použijte **SMTP relay** (`smtp-relay.gmail.com`) povolený z IP serveru.

Databáze (`C:\ProgramData\Tiskarny\tiskarny.db`) obsahuje heslo správce, SNMP community, heslo k SMTP a GitHub token. Instalace složku zpřístupní jen systému a správcům.

## Protokol

Když služba nejde nastartovat, podívejte se do `C:\ProgramData\Tiskarny\logs` a do prohlížeče služeb, jestli je služba spuštěná. Log aktualizací je `update-….log` ve stejné složce. Port v `C:\Program Files\Tiskarny\appsettings.json` (klíč `Urls`) musí sedět s pravidlem firewallu.
