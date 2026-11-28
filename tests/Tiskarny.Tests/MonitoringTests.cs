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
