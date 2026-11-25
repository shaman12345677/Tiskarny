using Tiskarny.Data;
using Tiskarny.Models;

namespace Tiskarny.Services;

public static class MailPolicy
{
    public const string SecretMask = "********";

    public const string CategoryOffline = "offline";
    public const string CategoryToner = "toner";
    public const string CategoryPaper = "paper";
    public const string CategoryJam = "jam";
    public const string CategoryService = "service";
    public const string CategoryWarning = "warning";

    public static bool IsSecretMask(string? value) =>
        string.IsNullOrEmpty(value) || value == SecretMask;

    public static string CategoryOf(string severity, string key, string? supplyKind = null)
    {
        if (severity == "warning")
            return CategoryWarning;

        if (key == "offline")
            return CategoryOffline;

        if (severity != "critical")
            return "other";

        if (!string.IsNullOrEmpty(supplyKind))
        {
            return supplyKind is "toner" or "drum" or "fuser" or "waste"
                ? CategoryToner
                : CategoryService;
        }

        if (key is "noToner" or "markerSupplyMissing" || key.StartsWith("toner|", StringComparison.Ordinal)
            || key.StartsWith("drum|", StringComparison.Ordinal) || key.StartsWith("fuser|", StringComparison.Ordinal)
            || key.StartsWith("waste|", StringComparison.Ordinal))
            return CategoryToner;

        if (key is "noPaper" or "inputTrayEmpty" or "outputFull" or "inputTrayMissing" or "outputTrayMissing")
            return CategoryPaper;

        if (key == "jammed")
            return CategoryJam;

        return CategoryService;
    }

    public static IReadOnlyList<RaisedAlert> FilterForMail(IReadOnlyList<RaisedAlert> alerts, SettingsStore settings)
    {
        var allowOffline = settings.Get(SettingKeys.MailOffline, "1") == "1";
        var allowToner = settings.Get(SettingKeys.MailToner, "1") == "1";
        var allowPaper = settings.Get(SettingKeys.MailPaper, "1") == "1";
        var allowJam = settings.Get(SettingKeys.MailJam, "1") == "1";
        var allowService = settings.Get(SettingKeys.MailService, "1") == "1";
        var allowWarning = settings.Get(SettingKeys.MailWarning, "1") == "1";
        return alerts.Where(a => a.Category switch
        {
            CategoryOffline => allowOffline,
            CategoryToner => allowToner,
            CategoryPaper => allowPaper,
            CategoryJam => allowJam,
            CategoryService => allowService,
            CategoryWarning => allowWarning,
            _ => false
        }).ToList();
    }

    public static bool IsWithinSendWindow(SettingsStore settings, DateTime? utc = null)
    {
        if (settings.Get(SettingKeys.MailWindowEnabled, "0") != "1")
            return true;

        var startText = settings.Get(SettingKeys.MailWindowStart, "06:00");
        var endText = settings.Get(SettingKeys.MailWindowEnd, "22:00");
        if (!TryParseTime(startText, out var start) || !TryParseTime(endText, out var end))
            return true;

        var local = Cas.Local(utc ?? DateTime.UtcNow);
        var now = local.TimeOfDay;
        if (start == end)
            return true;
        if (start < end)
            return now >= start && now < end;
        // přes půlnoc (např. 22:00–06:00 = povolený pás)
        return now >= start || now < end;
    }

    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return TimeSpan.TryParseExact(text.Trim(), ["hh\\:mm", "h\\:mm"], null, out time)
            || TimeSpan.TryParse(text.Trim(), out time);
    }
}
