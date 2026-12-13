using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;

namespace Tiskarny.Services;

public sealed record AppPaths(string DataDirectory, string DatabasePath, string LogDirectory);

public static class DataPaths
{
    public static AppPaths Resolve(string? configured)
    {
        var dir = string.IsNullOrWhiteSpace(configured)
            ? DefaultDirectory()
            : Path.GetFullPath(configured);
        if (!CanWrite(dir))
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tiskarny");
            Console.Error.WriteLine($"Do složky {dir} nelze zapisovat, data budou v {fallback}.");
            dir = fallback;
            Directory.CreateDirectory(dir);
        }

        var logs = Path.Combine(dir, "logs");
        Directory.CreateDirectory(logs);
        return new AppPaths(dir, Path.Combine(dir, "tiskarny.db"), logs);
    }

    private static string DefaultDirectory()
    {
        var root = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "Tiskarny");
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".pis");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public static class Passwords
{
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return false;
        var parts = stored.Split('.');
        if (parts.Length != 3 || parts[0] != "v1")
            return false;
        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public static class Cas
{
    public static readonly CultureInfo Cs = CultureInfo.GetCultureInfo("cs-CZ");
    private static readonly TimeZoneInfo Zone = LoadZone();

    public static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(AsUtc(utc), Zone);

    public static string Format(DateTime utc) => Local(utc).ToString("d. M. yyyy HH:mm", Cs);

    public static string Pred(DateTime utc, DateTime? nowUtc = null)
    {
        var delta = (nowUtc ?? DateTime.UtcNow) - AsUtc(utc);
        if (delta < TimeSpan.Zero || delta >= TimeSpan.FromHours(24))
            return Format(utc);
        if (delta < TimeSpan.FromSeconds(45))
            return "právě teď";
        if (delta < TimeSpan.FromHours(1))
        {
            var minutes = Math.Max(1, (int)delta.TotalMinutes);
            return "před " + Czech.Pocet(minutes, "minutou", "minutami", "minutami");
        }

        var hours = Math.Max(1, (int)delta.TotalHours);
        return "před " + Czech.Pocet(hours, "hodinou", "hodinami", "hodinami");
    }

    public static string Interval(int seconds)
    {
        if (seconds < 60)
            return "každých " + Czech.Pocet(seconds, "sekundu", "sekundy", "sekund");
        var minutes = Math.Max(1, seconds / 60);
        return minutes == 1
            ? "každou minutu"
            : "každé " + Czech.Pocet(minutes, "minutu", "minuty", "minut");
    }

    public static DateTime NowLocal(DateTime? utc = null) => Local(utc ?? DateTime.UtcNow);

    public static (int Year, int Month) CurrentYearMonth(DateTime? utc = null)
    {
        var local = NowLocal(utc);
        return (local.Year, local.Month);
    }

    private static TimeZoneInfo LoadZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(
                OperatingSystem.IsWindows() ? "Central Europe Standard Time" : "Europe/Prague");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Local;
        }
    }
}

public sealed class SettingsStore(AppDb db)
{
    private static readonly HashSet<string> EncryptedKeys = new(StringComparer.Ordinal)
    {
        SettingKeys.SmtpPassword,
        SettingKeys.ApnsKeyP8,
        SettingKeys.UpdateToken
    };

    /// <summary>SNMP community — šifrovat při ukládání, dešifrovat při čtení.</summary>
    public static string ProtectCommunity(string? community)
    {
        var value = string.IsNullOrWhiteSpace(community) ? "public" : community.Trim();
        if (Security.SecretBox.IsSealed(value))
            return Security.SecretBox.MigrateToCurrent(value);
        return Security.SecretBox.Seal(value);
    }

    public static string RevealCommunity(string? community)
    {
        if (string.IsNullOrWhiteSpace(community))
            return "public";
        if (Security.SecretBox.IsSealed(community))
            return Security.SecretBox.TryUnseal(community, out var plain) ? plain : "public";
        return community;
    }

    private Dictionary<string, string>? cache;

    public string Get(string key, string fallback = "")
    {
        var all = All();
        if (!all.TryGetValue(key, out var value) || value.Length == 0)
            return fallback;
        if (EncryptedKeys.Contains(key) && Security.SecretBox.IsSealed(value))
            return Security.SecretBox.TryUnseal(value, out var plain) ? plain : fallback;
        return value;
    }

    public int GetInt(string key, int fallback) =>
        int.TryParse(Get(key, ""), out var number) ? number : fallback;

    public Thresholds Thresholds() => new(GetInt(SettingKeys.Warning, 15), GetInt(SettingKeys.Critical, 5));

    public void Set(string key, string value)
    {
        cache = null;
        if (EncryptedKeys.Contains(key) && value.Length > 0)
        {
            if (Security.SecretBox.IsLegacySealed(value))
                value = Security.SecretBox.MigrateToCurrent(value);
            else if (!Security.SecretBox.IsSealed(value))
                value = Security.SecretBox.Seal(value);
        }
        var row = db.Settings.Find(key);
        if (row is null)
            db.Settings.Add(new Setting { Key = key, Value = value });
        else
            row.Value = value;
    }

    private Dictionary<string, string> All() =>
        cache ??= db.Settings.AsNoTracking().ToDictionary(s => s.Key, s => s.Value);
}

public sealed class SetupState
{
    private int ready;

    public async Task<bool> IsConfiguredAsync(AppDb db, CancellationToken ct)
    {
        var current = Volatile.Read(ref ready);
        if (current != 0)
            return current == 2;

        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKeys.Password, ct);
        var configured = !string.IsNullOrEmpty(row?.Value);
        Volatile.Write(ref ready, configured ? 2 : 1);
        return configured;
    }

    public void MarkConfigured() => Volatile.Write(ref ready, 2);
}
