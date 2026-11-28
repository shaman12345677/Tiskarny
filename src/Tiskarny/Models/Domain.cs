namespace Tiskarny.Models;

public sealed record Thresholds(int WarningPercent, int CriticalPercent);

public sealed record DeviceProblem(string Key, string Severity, string Message);

public sealed record SupplySnapshot(string Key, string Name, string Kind, int? Percent);

public sealed record SupplyReading(
    string Index,
    string Name,
    string Kind,
    string Color,
    int? Level,
    int? Max,
    int? Percent)
{
    public SupplySnapshot ToSnapshot() => new(KeyFor(Kind, Index, Name), Name, Kind, Percent);

    public static string KeyFor(string kind, string index, string name) => $"{kind}|{index}|{name}";
}

public sealed record PrinterReading(
    bool Online,
    string? Model,
    string? ReportedName,
    string? Serial,
    string? Display,
    int? PageCount,
    int? PageCountMono,
    int? PageCountColor,
    string Activity,
    IReadOnlyList<DeviceProblem> Problems,
    IReadOnlyList<SupplyReading> Supplies);

public sealed record ObservedState(
    bool Online,
    IReadOnlyList<DeviceProblem> Problems,
    IReadOnlyList<SupplySnapshot> Supplies);

public sealed record Presentation(string Status, string Message);

public sealed record RaisedAlert(
    Guid PrinterId,
    string PrinterName,
    string Severity,
    string Message,
    string Key = "",
    string Category = "other");

public static class FingerprintSet
{
    public static HashSet<string> Decode(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? new HashSet<string>(StringComparer.Ordinal)
            : text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);

    public static string Encode(IEnumerable<string> keys) =>
        string.Join('\n', keys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal));

    public static string Add(string? text, params string[] keys)
    {
        var set = Decode(text);
        foreach (var key in keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
                set.Add(key);
        }

        return Encode(set);
    }

    public static string Remove(string? text, string key)
    {
        var set = Decode(text);
        set.Remove(key);
        if (key == "online")
            set.Remove("offline");
        return Encode(set);
    }

    public static bool Contains(string? text, string key) =>
        !string.IsNullOrWhiteSpace(key) && Decode(text).Contains(key);
}

public static class ProblemCodec
{
    public static string Encode(IReadOnlyList<DeviceProblem> problems) =>
        string.Join('\n', problems.Select(p =>
            $"{p.Key}\t{p.Severity}\t{p.Message.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')}"));

    public static IReadOnlyList<DeviceProblem> Decode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var list = new List<DeviceProblem>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\t', 3);
            if (parts.Length < 3 || parts[0].Length == 0)
                continue;
            var severity = parts[1] == "critical" ? "critical" : "warning";
            list.Add(new DeviceProblem(parts[0], severity, parts[2]));
        }

        return list;
    }
}

public static class Stav
{
    public static string Nazev(string status) => status switch
    {
        "ready" => "Připravena",
        "printing" => "Tiskne",
        "warmup" => "Zahřívá se",
        "warning" => "Varování",
        "error" => "Chyba",
        "offline" => "Nedostupná",
        "unknown" => "Neznámý stav",
        "disabled" => "Pozastaveno",
        _ => "Neznámý stav"
    };

    public static int Rank(Printer printer)
    {
        if (!printer.Enabled)
            return 5;
        return printer.Status switch
        {
            "error" => 0,
            "warning" => 1,
            "offline" => 2,
            "unknown" => 3,
            _ => 4
        };
    }

    public static IEnumerable<Supply> MainSupplies(IEnumerable<Supply> supplies)
    {
        var ordered = Order(supplies).ToList();
        var toners = ordered.Where(s => s.Kind == "toner").Take(6).ToList();
        return toners.Count > 0 ? toners : ordered.Take(4);
    }

    public static IEnumerable<Supply> Order(IEnumerable<Supply> supplies) =>
        supplies
            .OrderBy(s => KindOrder(s.Kind))
            .ThenBy(s => ColorOrder(s.Color))
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase);

    private static int KindOrder(string kind) => kind switch
    {
        "toner" => 0,
        "drum" => 1,
        "fuser" => 2,
        "waste" => 3,
        _ => 4
    };

    private static int ColorOrder(string color) => color switch
    {
        "black" => 0,
        "cyan" => 1,
        "magenta" => 2,
        "yellow" => 3,
        _ => 4
    };
}
