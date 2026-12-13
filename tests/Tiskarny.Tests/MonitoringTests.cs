using Tiskarny.Models;
using Tiskarny.Services;
using Tiskarny.Snmp;

namespace Tiskarny.Tests;

public class MibParserTests
{
    [Fact]
    public void ParsesTonerJamAndPageCount()
    {
        var reading = MibParser.Parse(
        [
            Text("1.3.6.1.2.1.1.1.0", "HP LaserJet M428"),
            Text("1.3.6.1.2.1.1.5.0", "uctarna"),
            Int("1.3.6.1.2.1.25.3.5.1.1.1", 4),
            Raw("1.3.6.1.2.1.25.3.5.1.2.1", 0x04),
            Text("1.3.6.1.2.1.43.11.1.1.6.1.1", "Black Cartridge"),
            Int("1.3.6.1.2.1.43.11.1.1.8.1.1", 100),
            Int("1.3.6.1.2.1.43.11.1.1.9.1.1", 12),
            Text("1.3.6.1.2.1.43.11.1.1.6.1.2", "Waste Toner Box"),
            Int("1.3.6.1.2.1.43.11.1.1.8.1.2", 100),
            Int("1.3.6.1.2.1.43.11.1.1.9.1.2", 90),
            Int("1.3.6.1.2.1.43.10.2.1.4.1.1", 12345)
        ]);

        Assert.Equal("printing", reading.Activity);
        Assert.Contains(reading.Problems, p => p.Key == "jammed");
        Assert.Equal("uctarna", reading.ReportedName);
        Assert.Equal("HP LaserJet M428", reading.Model);
        Assert.Equal(12345, reading.PageCount);
        Assert.Null(reading.PageCountMono);
        Assert.Null(reading.PageCountColor);
        var black = Assert.Single(reading.Supplies, s => s.Color == "black");
        Assert.Equal("toner", black.Kind);
        Assert.Equal(12, black.Percent);
        var waste = Assert.Single(reading.Supplies, s => s.Kind == "waste");
        Assert.Equal(90, waste.Percent);
    }

    [Fact]
    public void ParsesHpMonoAndColorPageCounts()
    {
        var reading = MibParser.Parse(
        [
            Int("1.3.6.1.2.1.43.10.2.1.4.1.1", 20000),
            Int("1.3.6.1.4.1.11.2.3.9.4.2.1.4.1.2.6.0", 15000),
            Int("1.3.6.1.4.1.11.2.3.9.4.2.1.4.1.2.7.0", 5000)
        ]);

        Assert.Equal(20000, reading.PageCount);
        Assert.Equal(15000, reading.PageCountMono);
        Assert.Equal(5000, reading.PageCountColor);
    }

    [Fact]
    public void UsesRfcColumnNumbersWhenDescriptionIsInColumnFive()
    {
        var reading = MibParser.Parse(
        [
            Text("1.3.6.1.2.1.43.11.1.1.5.1.1", "Cyan Toner"),
            Int("1.3.6.1.2.1.43.11.1.1.7.1.1", 200),
            Int("1.3.6.1.2.1.43.11.1.1.8.1.1", 50)
        ]);

        var cyan = Assert.Single(reading.Supplies);
        Assert.Equal("cyan", cyan.Color);
        Assert.Equal(25, cyan.Percent);
    }

    [Fact]
    public void LowPaperIsTheHighBit()
    {
        // Bez hrPrinterStatus (activity unknown) a bez tray levels — bit zůstane.
        var reading = MibParser.Parse([Raw("1.3.6.1.2.1.25.3.5.1.2.1", 0x80)]);
        Assert.Contains(reading.Problems, p => p.Key == "lowPaper");
    }

    [Fact]
    public void IgnoresEmptyUnusedTrayWhenAnotherHasPaper()
    {
        // Bit 13 = inputTrayEmpty; tray 1 prázdný, tray 2 má papír.
        var reading = MibParser.Parse(
        [
            Int("1.3.6.1.2.1.25.3.5.1.1.1", 3),
            Raw("1.3.6.1.2.1.25.3.5.1.2.1", 0x00, 0x04),
            Int("1.3.6.1.2.1.43.8.2.1.10.1.1", 0),
            Int("1.3.6.1.2.1.43.8.2.1.10.1.2", 250)
        ]);

        Assert.DoesNotContain(reading.Problems, p => p.Key is "inputTrayEmpty" or "noPaper" or "lowPaper");
    }

    [Fact]
    public void KeepsNoPaperWhenAllTraysAreEmpty()
    {
        var reading = MibParser.Parse(
        [
            Int("1.3.6.1.2.1.25.3.5.1.1.1", 3),
            Raw("1.3.6.1.2.1.25.3.5.1.2.1", 0x40),
            Int("1.3.6.1.2.1.43.8.2.1.10.1.1", 0),
            Int("1.3.6.1.2.1.43.8.2.1.10.1.2", 0)
        ]);

        Assert.Contains(reading.Problems, p => p.Key == "noPaper");
    }

    [Fact]
    public void IgnoresEmptyTrayNoiseWhenReadyAndNoTrayLevels()
    {
        var reading = MibParser.Parse(
        [
            Int("1.3.6.1.2.1.25.3.5.1.1.1", 3),
            Raw("1.3.6.1.2.1.25.3.5.1.2.1", 0x00, 0x04)
        ]);

        Assert.DoesNotContain(reading.Problems, p => p.Key == "inputTrayEmpty");
    }

    [Fact]
    public void ClassifiesCzechDrumAndWaste()
    {
        Assert.Equal(("drum", "black"), MibParser.Classify("Válec černý", null));
        Assert.Equal("waste", MibParser.Classify("Odpadní nádoba", 3).Kind);
    }

    [Theory]
    [InlineData(12, 100, 12)]
    [InlineData(0, 100, 0)]
    [InlineData(-2, 100, null)]
    [InlineData(40, -1, 40)]
    [InlineData(0, 0, null)]
    public void PercentFollowsPrinterMib(int level, int max, int? expected) =>
        Assert.Equal(expected, MibParser.Percent(level, max));

    private static MibBinding Text(string oid, string value) => new(oid, new MibData.Text(value));
    private static MibBinding Int(string oid, long value) => new(oid, new MibData.Int(value));
    private static MibBinding Raw(string oid, params byte[] value) => new(oid, new MibData.Raw(value));
}

public class HealthTests
{
    private static readonly Thresholds Limits = new(15, 5);
    private static readonly Guid Id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public void PrintingWithLowTonerIsWarning()
    {
        var reading = new PrinterReading(true, "M428", "uctarna", null, null, 10, null, null, "printing", [],
        [
            new SupplyReading("1.1", "Black Cartridge", "toner", "black", 12, 100, 12)
        ]);

        var view = HealthEvaluator.Present(reading, Limits);
        Assert.Equal("warning", view.Status);
        Assert.Contains("Tiskne", view.Message);
        Assert.Contains("Black Cartridge", view.Message);
    }

    [Fact]
    public void JamBeatsPrinting()
    {
        var reading = new PrinterReading(true, null, null, null, null, null, null, null, "printing",
            [new DeviceProblem("jammed", "critical", "Zaseknutý papír")], []);
        var view = HealthEvaluator.Present(reading, Limits);
        Assert.Equal("error", view.Status);
        Assert.Contains("Zaseknutý papír", view.Message);
    }

    [Fact]
    public void FirstPollReportsExistingProblemsOnce()
    {
        var current = State(online: true, problems: [new DeviceProblem("jammed", "critical", "Zaseknutý papír")],
            supplies: [new SupplySnapshot("toner|1.1|Black", "Black", "toner", 4)]);
        var first = HealthEvaluator.Diff(Id, "Účtárna", null, current, Limits);
        Assert.Contains(first, a => a.Message == "Zaseknutý papír" && a.Severity == "critical");
        Assert.Contains(first, a => a.Severity == "critical" && a.Message.Contains("Black"));

        var again = HealthEvaluator.Diff(Id, "Účtárna", current, current, Limits);
        Assert.Empty(again);
    }

    [Fact]
    public void OfflineIsReportedOnlyOnChange()
    {
        var online = State(true, [], []);
        var offline = State(false, [], []);
        var down = HealthEvaluator.Diff(Id, "Účtárna", online, offline, Limits);
        Assert.Contains(down, a => a.Severity == "critical");
        Assert.Empty(HealthEvaluator.Diff(Id, "Účtárna", offline, offline, Limits));
        var back = HealthEvaluator.Diff(Id, "Účtárna", offline, online, Limits);
        Assert.Contains(back, a => a.Severity == "info" && a.Message.Contains("dostupná"));
    }

    [Fact]
    public void WasteWarnsWhenAlmostFull()
    {
        Assert.Equal("warning", SupplyBand.Of(new SupplySnapshot("w", "Odpad", "waste", 90), Limits));
        Assert.Equal("critical", SupplyBand.Of(new SupplySnapshot("w", "Odpad", "waste", 96), Limits));
        Assert.Equal("ok", SupplyBand.Of(new SupplySnapshot("w", "Odpad", "waste", 20), Limits));
    }

    [Fact]
    public void EmailListsOnlyActionableAlerts()
    {
        var mail = EmailText.Compose(
        [
            new RaisedAlert(Id, "Účtárna", "info", "Doplněno", "toner|1"),
            new RaisedAlert(Id, "Účtárna", "warning", "Málo: Black (10 %)", "toner|1", MailPolicy.CategoryWarning)
        ], "http://server:5080");
        Assert.NotNull(mail);
        Assert.Contains("Účtárna", mail.Value.Subject);
        Assert.Contains("http://server:5080/tiskarna/" + Id, mail.Value.Body);
        Assert.DoesNotContain("Doplněno", mail.Value.Body);
    }

    [Fact]
    public void DiffAlertsCarryFingerprintKeys()
    {
        var online = State(true, [], []);
        var offline = State(false, [], []);
        var down = HealthEvaluator.Diff(Id, "Účtárna", online, offline, Limits);
        Assert.Contains(down, a => a.Key == "offline" && a.Severity == "critical");
        var back = HealthEvaluator.Diff(Id, "Účtárna", offline, online, Limits);
        Assert.Contains(back, a => a.Key == "online" && a.Severity == "info");
    }

    [Fact]
    public void FingerprintSetAddRemove()
    {
        var state = FingerprintSet.Add(null, "offline", "toner|1");
        Assert.True(FingerprintSet.Contains(state, "offline"));
        state = FingerprintSet.Remove(state, "online");
        Assert.False(FingerprintSet.Contains(state, "offline"));
        Assert.True(FingerprintSet.Contains(state, "toner|1"));
        state = FingerprintSet.Remove(state, "toner|1");
        Assert.Equal("", state);
    }

    private static ObservedState State(bool online, IReadOnlyList<DeviceProblem> problems, IReadOnlyList<SupplySnapshot> supplies) =>
        new(online, problems, supplies);
}

public class IpRangeTests
{
    [Fact]
    public void Slash24SkipsNetworkAndBroadcast()
    {
        Assert.True(IpRange.TryParse("192.168.1.20/24", out var hosts, out var error), error);
        Assert.Equal(254, hosts.Count);
        Assert.Equal("192.168.1.1", hosts[0].ToString());
        Assert.Equal("192.168.1.254", hosts[^1].ToString());
    }

    [Fact]
    public void RejectsATooWideNetwork()
    {
        Assert.False(IpRange.TryParse("10.0.0.0/16", out _, out var error));
        Assert.Contains("/22", error);
    }

    [Fact]
    public void ParsesAShortRange()
    {
        Assert.True(IpRange.TryParse("10.0.0.5-10.0.0.7", out var hosts, out _));
        Assert.Equal(3, hosts.Count);
    }
}

public class PasswordTests
{
    [Fact]
    public void HashVerifiesOnlyTheSamePassword()
    {
        var hash = Passwords.Hash("spravne-heslo");
        Assert.True(Passwords.Verify("spravne-heslo", hash));
        Assert.False(Passwords.Verify("jine-heslo", hash));
        Assert.False(Passwords.Verify("spravne-heslo", "rozbite"));
    }
}

public class TimeTests
{
    [Fact]
    public void RelativeTimeUsesCzech()
    {
        var now = new DateTime(2026, 11, 25, 16, 0, 0, DateTimeKind.Utc);
        Assert.Equal("právě teď", Cas.Pred(now.AddSeconds(-10), now));
        Assert.Equal("před 5 minutami", Cas.Pred(now.AddMinutes(-5), now));
        Assert.Equal("před 1 hodinou", Cas.Pred(now.AddHours(-1), now));
    }
}

public class PageStatsTests
{
    [Fact]
    public void PrintedIsLastMinusStart()
    {
        Assert.Equal(120, PageStats.Printed(1000, 1120));
        Assert.Null(PageStats.Printed(1000, 900));
        Assert.Null(PageStats.Printed(null, 10));
    }

    [Fact]
    public void LifetimeTextSplitsColorWhenBothPresent()
    {
        var text = PageStats.LifetimeText(20000, 15000, 5000);
        Assert.Contains("čb", text);
        Assert.Contains("barevně", text);
        Assert.Contains("celkem", text);
    }

    [Fact]
    public void MonthUsageUsesDeltas()
    {
        var month = new PageMonth
        {
            StartTotal = 1000,
            LastTotal = 1300,
            StartMono = 800,
            LastMono = 1000,
            StartColor = 200,
            LastColor = 300
        };
        var text = PageStats.MonthUsageText(month);
        Assert.Contains("čb", text);
        Assert.Contains("barevně", text);
    }
}

public class MailPolicyTests
{
    [Fact]
    public void DayWindowAllowsMidday()
    {
        Assert.True(MailPolicy.TryParseTime("06:00", out var start));
        Assert.True(MailPolicy.TryParseTime("22:00", out var end));
        Assert.True(start < end);
        var noon = TimeSpan.FromHours(12);
        Assert.True(noon >= start && noon < end);
    }

    [Fact]
    public void SecretMaskIsRecognized()
    {
        Assert.True(MailPolicy.IsSecretMask(MailPolicy.SecretMask));
        Assert.True(MailPolicy.IsSecretMask(""));
        Assert.False(MailPolicy.IsSecretMask("github_pat_abc"));
    }

    [Fact]
    public void MailCategoriesSplitCriticalByTopic()
    {
        Assert.Equal(MailPolicy.CategoryOffline, MailPolicy.CategoryOf("critical", "offline"));
        Assert.Equal(MailPolicy.CategoryJam, MailPolicy.CategoryOf("critical", "jammed"));
        Assert.Equal(MailPolicy.CategoryToner, MailPolicy.CategoryOf("critical", "noToner"));
        Assert.Equal(MailPolicy.CategoryToner, MailPolicy.CategoryOf("critical", "markerSupplyMissing"));
        Assert.Equal(MailPolicy.CategoryToner, MailPolicy.CategoryOf("critical", "toner|1|Black", "toner"));
        Assert.Equal(MailPolicy.CategoryPaper, MailPolicy.CategoryOf("critical", "noPaper"));
        Assert.Equal(MailPolicy.CategoryPaper, MailPolicy.CategoryOf("critical", "inputTrayEmpty"));
        Assert.Equal(MailPolicy.CategoryService, MailPolicy.CategoryOf("critical", "doorOpen"));
        Assert.Equal(MailPolicy.CategoryService, MailPolicy.CategoryOf("critical", "serviceRequested"));
        Assert.Equal(MailPolicy.CategoryWarning, MailPolicy.CategoryOf("warning", "lowPaper"));
        Assert.Equal(MailPolicy.CategoryWarning, MailPolicy.CategoryOf("warning", "toner|1|Black", "toner"));
    }

    [Fact]
    public void ApiTokenHashIsStableAndDistinct()
    {
        var a = ApiTokenService.Hash("tk_abc");
        var b = ApiTokenService.Hash("tk_abc");
        var c = ApiTokenService.Hash("tk_xyz");
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.Equal(64, a.Length);
    }
}


public class SecretBoxTests
{
    [Fact]
    public void SealRoundTripUsesV2Prefix()
    {
        var sealedValue = Tiskarny.Security.SecretBox.Seal("tajne-heslo");
        Assert.StartsWith(Tiskarny.Security.SecretBox.PrefixV2, sealedValue);
        Assert.True(Tiskarny.Security.SecretBox.TryUnseal(sealedValue, out var plain));
        Assert.Equal("tajne-heslo", plain);
    }

    [Fact]
    public void DistributableSealUsesV1AndRoundTrips()
    {
        var sealedValue = Tiskarny.Security.SecretBox.SealDistributable("push-secret");
        Assert.StartsWith(Tiskarny.Security.SecretBox.PrefixV1, sealedValue);
        Assert.True(Tiskarny.Security.SecretBox.TryUnseal(sealedValue, out var plain));
        Assert.Equal("push-secret", plain);
    }

    [Fact]
    public void LegacyV1StillUnseals()
    {
        // Stejný algoritmus jako historické s1 (pro migraci DB).
        var sealedV1 = SealLegacy("legacy-secret");
        Assert.True(Tiskarny.Security.SecretBox.IsLegacySealed(sealedV1));
        Assert.True(Tiskarny.Security.SecretBox.TryUnseal(sealedV1, out var plain));
        Assert.Equal("legacy-secret", plain);
        var migrated = Tiskarny.Security.SecretBox.MigrateToCurrent(sealedV1);
        Assert.StartsWith(Tiskarny.Security.SecretBox.PrefixV2, migrated);
        Assert.True(Tiskarny.Security.SecretBox.TryUnseal(migrated, out var plain2));
        Assert.Equal("legacy-secret", plain2);
    }

    private static string SealLegacy(string plaintext)
    {
        // Duplikace s1 jen pro test — ověří zpětnou kompatibilitu Unseal.
        byte[] PartA = [0xA3,0x19,0x5E,0xC2,0x77,0x0B,0xD4,0x91,0x3F,0x68,0xE1,0x2C,0x94,0x57,0x0A,0xBD];
        byte[] PartB = [0x5C,0xE6,0x21,0x8F,0x14,0xA9,0x73,0x40,0xD8,0x05,0xBE,0x6A,0xF1,0x3C,0x87,0x29];
        byte[] PartC = [0x11,0xC8,0x46,0x9D,0x2A,0xF5,0x60,0x83,0xE7,0x1B,0x4F,0xA0,0x75,0xD2,0x08,0x6E];
        var key = new byte[32];
        for (var i = 0; i < 16; i++)
        {
            key[i] = (byte)(PartA[i] ^ PartB[i] ^ 0x5A);
            key[16 + i] = (byte)(PartB[i] ^ PartC[i] ^ 0xA5);
        }
        var mix = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("cz.samek.tiskarny|apns|2026"));
        for (var i = 0; i < 32; i++) key[i] ^= mix[i];
        var plain = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var nonce = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        var aad = System.Text.Encoding.UTF8.GetBytes("tiskarny-apns-appstore-v1");
        using var aes = new System.Security.Cryptography.AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plain, cipher, tag, aad);
        var packed = new byte[nonce.Length + cipher.Length + tag.Length];
        Buffer.BlockCopy(nonce, 0, packed, 0, nonce.Length);
        Buffer.BlockCopy(cipher, 0, packed, nonce.Length, cipher.Length);
        Buffer.BlockCopy(tag, 0, packed, nonce.Length + cipher.Length, tag.Length);
        return "tiskarny.s1." + Convert.ToBase64String(packed);
    }
}

public class UpdateSecurityTests
{
    [Fact]
    public void AllowsOnlyHttpsGithubHosts()
    {
        Assert.True(UpdateChecker.IsAllowedDownloadUrl("https://github.com/org/repo/releases/download/v1/a.zip"));
        Assert.True(UpdateChecker.IsAllowedDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset-2e65be/1/2"));
        Assert.False(UpdateChecker.IsAllowedDownloadUrl("http://github.com/org/repo/a.zip"));
        Assert.False(UpdateChecker.IsAllowedDownloadUrl("https://evil.example/a.zip"));
    }

    [Fact]
    public void ParsesSha256File()
    {
        var hash = new string('a', 64);
        Assert.Equal(hash, UpdateChecker.ParseSha256File(hash + " *Tiskarny-1.0.0-win-x64.zip\n", "Tiskarny-1.0.0-win-x64.zip"));
        Assert.Equal(hash, UpdateChecker.ParseSha256File(hash + "\n", "anything.zip"));
    }

    [Fact]
    public void ParsesGithubAssetDigest()
    {
        var hash = new string('b', 64);
        Assert.Equal(hash, UpdateChecker.ParseDigestField("sha256:" + hash));
        Assert.Equal(hash, UpdateChecker.ParseDigestField("SHA256:" + hash.ToUpperInvariant()));
        Assert.Null(UpdateChecker.ParseDigestField("md5:deadbeef"));
        Assert.Null(UpdateChecker.ParseDigestField(""));
    }

    [Fact]
    public void SafeExtractRejectsZipSlip()
    {
        var work = Path.Combine(Path.GetTempPath(), "tiskarny-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var zipPath = Path.Combine(work, "bad.zip");
        var extract = Path.Combine(work, "out");
        using (var zs = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = zs.CreateEntry("../evil.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("x");
        }
        Assert.Throws<InvalidOperationException>(() => UpdateChecker.SafeExtractZip(zipPath, extract));
    }
}
