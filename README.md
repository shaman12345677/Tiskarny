# Sledování tiskáren

Aplikace pro Windows Server. Běží jako služba a v prohlížeči ukazuje stav síťových tiskáren: jestli tisknou, jakou hlásí chybu a kolik zbývá toneru. Když se stav zhorší, zapíše událost a volitelně pošle e-mail.

Tiskárny se čtou přes SNMP, verze 1 a 2c, standardní Printer-MIB. Funguje to u běžných síťových strojů (HP, Kyocera, Canon, Brother, Xerox, Ricoh, Epson, Lexmark, Konica Minolta, Sharp, OKI a dalších), pokud mají SNMP zapnuté.

## Sestavení

Na počítači s [.NET SDK 10](https://dotnet.microsoft.com/download). Pro EXE instalátor i [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\sestavit.ps1
```

Vznikne složka `publish`, zip `dist\Tiskarny-x.y.z-win-x64.zip` a (pokud je ISCC) `dist\Tiskarny-x.y.z-win-x64-setup.exe`. Na serveru nemusí být nainstalovaný .NET.

## Instalace na server

**Doporučeno — setup.exe**

1. Stáhněte `Tiskarny-*-win-x64-setup.exe` z [GitHub Releases](https://github.com/shaman12345677/Tiskarny/releases).
2. Spusťte jako správce, v průvodci potvrďte složku a port (výchozí **5080**).
3. **První heslo** nastavte na serveru přes `http://127.0.0.1:5080` (vzdálený přístup k `/prvni-spusteni` je zablokovaný). Pak můžete otevřít `http://jmeno-serveru:5080` a přidat tiskárny.

Tichá instalace: `Tiskarny-…-setup.exe /SILENT /PORT=5088`

**Alternativa — zip**

1. Stáhněte zip, rozbalte na server.
2. V PowerShellu jako správce: `powershell -ExecutionPolicy Bypass -File .\instalace.ps1` (jiný port: `-Port 5088`).

Služba se jmenuje **Sledování tiskáren**, po pádu se sama spustí znovu. Síť `/24` umí projít stránka Hledat. Větší než `/22` (1024 adres) ne.

Odinstalace: z nabídky Start / „Přidat nebo odebrat programy“, nebo:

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

Widget se obnovuje **APNs pushem** ze serveru (stejné alerty jako e-mail) — bez WireGuard. Oficiální release z GitHubu má `apns.sealed` v balíčku, takže push funguje po instalaci bez ručního Apple nastavení. Preferované: CI secrets (`APNS_*`) při tagu přegenerují sealed. Dočasně může být distributable `Security/apns.sealed` ve větvi release (s1 — není secret vault). Alternativa: Key ID / Team ID / `.p8` v Nastavení.

## Report spotřeby stran

Stránka **Report** (`/report`) ukáže za zvolený měsíc vytištěné strany u všech tiskáren (čb / barevně / celkem). Lze **odeslat e-mailem** na zadané adresy (SMTP z Nastavení) nebo **Tisk / PDF** (v dialogu tisku „Uložit jako PDF“).

## Automatické aktualizace

Repo je **veřejné**. Služba jednou po startu a pak **jednou denně** zkontroluje [GitHub Releases](https://github.com/shaman12345677/Tiskarny/releases). Když najde novější verzi, stáhne zip **jen z GitHub hostitelů**, ověří **SHA-256** (`*-win-x64.zip.sha256`), bezpečně rozbalí archiv, zastaví službu, nahradí soubory v `C:\Program Files\Tiskarny` a znovu ji spustí. Data v `C:\ProgramData\Tiskarny` se nemění. Bez kontrolního souboru se aktualizace **neprovede**.

V **Nastavení** stačí nechat zapnuté „Automaticky stahovat…“ (nebo vypnout). Tlačítko **Zkontrolovat aktualizaci** spustí kontrolu hned.

## APNs klíč (release)

Plaintext `.p8` **nedávejte** do gitu. Release balíček bere `apns.sealed` takto:

1. **CI secrets** (preferováno) — při tagu `sestavit.ps1` vyrobí nový distributable sealed:
   | Secret | Obsah |
   |--------|--------|
   | `APNS_KEY_ID` | Key ID z Apple Developer |
   | `APNS_TEAM_ID` | Team ID |
   | `APNS_P8_PEM` | celý obsah `.p8` (PEM) nebo base64 PEM |
   | `APNS_BUNDLE_ID` | volitelné, výchozí `cz.samek.tiskarny` |
   | `APNS_SANDBOX` | volitelné, `1` = sandbox |
2. **Fallback** — pokud secrets chybí, použije se `src/Tiskarny/Security/apns.sealed` (s1, stejný klíč ve všech instalacích). Po nastavení secrets soubor z gitu ideálně odstraňte a rotujte klíč.

Po rotaci klíče secrets aktualizujte (nebo přegenerujte sealed) a vydejte nový tag.

Lokálně (jeden server) bez CI:

```bash
dotnet run --project tools/SealApns -- \
  --key-id KEYID --team-id TEAMID --p8 /cesta/AuthKey_XXX.p8 \
  --out "%ProgramData%\Tiskarny\apns.sealed"
```

Pro ruční přibalení do publish použijte `--distributable`. SMTP heslo, SNMP community a ruční `.p8` v DB jsou `tiskarny.s2.` (klíč stroje).

## Vydání nové verze

1. Zvyšte `<Version>` v `src\Tiskarny\Tiskarny.csproj` (např. `1.1.1`).
2. Commitněte změny.
3. Vytvořte a pushněte tag stejné verze:

```powershell
git tag v1.1.1
git push origin main
git push origin v1.1.1
```

GitHub Actions sestaví zip + `*-setup.exe` a založí Release. Servery s automatickými aktualizacemi si verzi stáhnou samy.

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
