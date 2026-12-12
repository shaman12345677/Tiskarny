using System.Text.Json;
using Tiskarny.Security;

const string DefaultBundleId = "cz.samek.tiskarny";

if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
{
    Console.WriteLine("""
        SealApns — zašifruje APNs údaje do lokálního apns.sealed (AES s2, klíč vázaný na stroj).

        DŮLEŽITÉ: výstup NIKDY necommitujte do gitu. Soubor patří jen na server
        (např. C:\ProgramData\Tiskarny\apns.sealed) nebo vedle EXE.

        Použití:
          dotnet run --project tools/SealApns -- \
            --key-id KEYID \
            --team-id TEAMID \
            --p8 /cesta/AuthKey_XXX.p8 \
            [--bundle-id cz.samek.tiskarny] \
            [--sandbox] \
            [--out "%ProgramData%\Tiskarny\apns.sealed"]
        """);
    return args.Length == 0 ? 1 : 0;
}

string? keyId = null, teamId = null, p8Path = null, bundleId = DefaultBundleId;
var production = true;
var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
var outPath = Path.GetFullPath(Path.Combine(
    string.IsNullOrWhiteSpace(programData) ? "." : programData,
    "Tiskarny",
    "apns.sealed"));

for (var i = 0; i < args.Length; i++)
{
    var a = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("Chybí hodnota u " + a);

    switch (a)
    {
        case "--key-id": keyId = Next(); break;
        case "--team-id": teamId = Next(); break;
        case "--p8": p8Path = Next(); break;
        case "--bundle-id": bundleId = Next(); break;
        case "--out": outPath = Path.GetFullPath(Next()); break;
        case "--sandbox": production = false; break;
        case "--production": production = true; break;
        default:
            Console.Error.WriteLine("Neznámý argument: " + a);
            return 1;
    }
}

if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(teamId) || string.IsNullOrWhiteSpace(p8Path))
{
    Console.Error.WriteLine("Povinné: --key-id, --team-id, --p8");
    return 1;
}

if (!File.Exists(p8Path))
{
    Console.Error.WriteLine("Soubor .p8 neexistuje: " + p8Path);
    return 1;
}

var p8 = File.ReadAllText(p8Path).Trim();
if (!p8.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal))
{
    var compact = p8.Replace(" ", "", StringComparison.Ordinal)
        .Replace("\r", "", StringComparison.Ordinal)
        .Replace("\n", "", StringComparison.Ordinal);
    p8 = "-----BEGIN PRIVATE KEY-----\n" + compact + "\n-----END PRIVATE KEY-----";
}

var sealedText = BundledApns.SealPayload(keyId!, teamId!, bundleId ?? DefaultBundleId, p8, production);
Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
File.WriteAllText(outPath, sealedText + Environment.NewLine);

var check = SecretBox.Unseal(sealedText.Trim());
if (!check.Contains(keyId!, StringComparison.Ordinal))
{
    Console.Error.WriteLine("Interní chyba: ověření schránky selhalo.");
    return 2;
}

Console.WriteLine("OK — zapsáno: " + outPath);
Console.WriteLine(production
    ? "Režim: Production (App Store / TestFlight)"
    : "Režim: Sandbox (Xcode debug)");
Console.WriteLine("Plaintext .p8 ani apns.sealed do gitu nedávejte.");
return 0;
