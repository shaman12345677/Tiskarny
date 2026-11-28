using System.Globalization;
using System.Text;
using Tiskarny.Models;

namespace Tiskarny.Snmp;

public static class MibParser
{
    private static readonly (int Bit, string Key, string Severity, string Message)[] ErrorBits =
    [
        (0, "lowPaper", "warning", "Málo papíru"),
        (1, "noPaper", "critical", "Došel papír"),
        (2, "lowToner", "warning", "Málo toneru"),
        (3, "noToner", "critical", "Došel toner"),
        (4, "doorOpen", "critical", "Otevřená dvířka"),
        (5, "jammed", "critical", "Zaseknutý papír"),
        (6, "offline", "critical", "Tiskárna hlásí, že je offline"),
        (7, "serviceRequested", "critical", "Tiskárna vyžaduje servis"),
        (8, "inputTrayMissing", "warning", "Chybí vstupní zásobník"),
        (9, "outputTrayMissing", "warning", "Chybí výstupní zásobník"),
        (10, "markerSupplyMissing", "critical", "Chybí toner nebo kazeta"),
        (11, "outputNearFull", "warning", "Výstupní zásobník je téměř plný"),
        (12, "outputFull", "critical", "Výstupní zásobník je plný"),
        (13, "inputTrayEmpty", "critical", "Prázdný vstupní zásobník"),
        (14, "overduePreventMaint", "warning", "Je nutná údržba")
    ];

    public static PrinterReading Parse(IReadOnlyList<MibBinding> bindings)
    {
        var byOid = new Dictionary<string, MibBinding>(StringComparer.Ordinal);
        foreach (var binding in bindings)
            byOid[Normalize(binding.Oid)] = binding;

        var sysDescr = TextAt(byOid, Oids.SysDescr);
        var sysName = TextAt(byOid, Oids.SysName);
        var deviceIndex = ChooseDevice(byOid);
        var statusCode = IntAt(byOid, Oids.HrPrinterStatus + "." + deviceIndex);
        var activity = statusCode switch
        {
            3 => "ready",
            4 => "printing",
            5 => "warmup",
            _ => "unknown"
        };

        var model = FirstText(byOid, Oids.HrDeviceDescr + "." + deviceIndex) ?? sysDescr;
        var serial = FirstText(byOid, Oids.Serial + "." + deviceIndex) ?? FirstUnder(byOid, Oids.Serial);
        var printerName = FirstText(byOid, Oids.PrinterName + "." + deviceIndex) ?? FirstUnder(byOid, Oids.PrinterName);
        var reported = FirstFilled(sysName, printerName);
        var display = JoinUnder(byOid, Oids.Console);
        var pageCount = MaxUnder(byOid, Oids.LifeCount) ?? IntAt(byOid, Oids.HpTotalPages);
        var mono = IntAt(byOid, Oids.HpMonoPages);
        var color = IntAt(byOid, Oids.HpColorPages);
        var supplies = ReadSupplies(byOid);
        var problems = ReadProblems(byOid, deviceIndex, display, activity);

        return new PrinterReading(
            Online: true,
            Model: Trim(model, 300),
            ReportedName: Trim(reported, 200),
            Serial: Trim(serial, 120),
            Display: Trim(display, 500),
            PageCount: ToPages(pageCount),
            PageCountMono: ToPages(mono),
            PageCountColor: ToPages(color),
            Activity: activity,
            Problems: problems,
            Supplies: supplies);
    }

    private static int? ToPages(long? value) =>
        value is null or < 0 ? null : (int)Math.Min(value.Value, int.MaxValue);

    public static int? Percent(long? level, long? max)
    {
        if (level is null or < 0)
            return null;
        if (max is > 0)
            return (int)Math.Clamp(Math.Round(100.0 * level.Value / max.Value), 0, 100);
        if (level == 0 || level > 100)
            return null;
        return (int)level.Value;
    }

    public static (string Kind, string Color) Classify(string name, int? supplyClass)
    {
        var folded = Fold(name);
        if (ContainsAny(folded, "waste", "odpad", "zbytk", "surplus", "collection"))
            return ("waste", "other");

        var color = ColorOf(folded);
        if (ContainsAny(folded, "drum", "valec", "opc", "photoconductor", "imaging unit", "imaging kit"))
            return ("drum", color);
        if (ContainsAny(folded, "fuser", "zapek", "fixac"))
            return ("fuser", "other");
        if (supplyClass == 4)
            return ("waste", color == "other" ? "other" : color);
        if (ContainsAny(folded, "toner", "cartridge", "kazet", "inkoust", "inkjet")
            || folded == "ink" || folded.StartsWith("ink ", StringComparison.Ordinal) || folded.Contains(" ink", StringComparison.Ordinal))
            return ("toner", color);
        if (color != "other")
            return ("toner", color);
        return ("other", "other");
    }

    private static readonly HashSet<string> EmptyTrayNoiseKeys = new(StringComparer.Ordinal)
    {
        "lowPaper", "noPaper", "inputTrayEmpty"
    };

    private static List<DeviceProblem> ReadProblems(
        IReadOnlyDictionary<string, MibBinding> byOid,
        string deviceIndex,
        string? display,
        string activity)
    {
        var problems = new List<DeviceProblem>();
        var errorOid = Oids.HrPrinterError + "." + deviceIndex;
        var hasErrorObject = byOid.Keys.Any(oid => oid.StartsWith(Oids.HrPrinterError + ".", StringComparison.Ordinal));
        if (byOid.TryGetValue(errorOid, out var errorBinding) || TryFirstUnder(byOid, Oids.HrPrinterError, out errorBinding))
        {
            var raw = Bytes(errorBinding.Data);
            if (raw is { Length: > 0 })
            {
                foreach (var bit in ErrorBits)
                {
                    if (Bit(raw, bit.Bit))
                        problems.Add(new DeviceProblem(bit.Key, bit.Severity, bit.Message));
                }
            }
        }

        if (problems.Count == 0 && !hasErrorObject)
        {
            foreach (var alert in ReadAlerts(byOid))
                problems.Add(alert);
        }

        if (problems.Count == 0 && display is not null && CriticalDisplay(display) is string displayMessage)
            problems.Add(new DeviceProblem("display:" + Fold(displayMessage), "critical", displayMessage));

        // Prázdný nepoužívaný zásobník často nechá bit noPaper/inputTrayEmpty, i když druhý má papír.
        if (ShouldSuppressEmptyTrayNoise(byOid, activity, problems))
            problems.RemoveAll(p => EmptyTrayNoiseKeys.Contains(p.Key));

        return problems;
    }

    /// <summary>
    /// true = aspoň jeden zásobník má papír; false = všechny známé jsou prázdné; null = SNMP tray data chybí.
    /// prtInputCurrentLevel: &gt;0 papír, 0 prázdný, -2 „nějaký papír“, -1/-3 neznámé.
    /// </summary>
    private static bool? AnyInputHasPaper(IReadOnlyDictionary<string, MibBinding> byOid)
    {
        var rows = Group(byOid, Oids.Inputs);
        if (rows.Count == 0)
            return null;

        var sawLevel = false;
        foreach (var columns in rows.Values)
        {
            if (!columns.TryGetValue(10, out var levelBinding))
                continue;
            var level = Int(levelBinding.Data);
            if (level is null)
                continue;
            sawLevel = true;
            if (level > 0 || level == -2)
                return true;
        }

        return sawLevel ? false : null;
    }

    private static bool ShouldSuppressEmptyTrayNoise(
        IReadOnlyDictionary<string, MibBinding> byOid,
        string activity,
        List<DeviceProblem> problems)
    {
        if (!problems.Any(p => EmptyTrayNoiseKeys.Contains(p.Key)))
            return false;
        // Skutečná závada (zaseknutí, dvířka…) — papírový bit necháme.
        if (problems.Any(p => p.Key is "jammed" or "doorOpen" or "offline" or "serviceRequested"))
            return false;

        var paper = AnyInputHasPaper(byOid);
        if (paper == true)
            return true;
        if (paper == false)
            return false;

        // Bez tray levels: ready/printing + prázdný tray = typický false positive u více zásobníků.
        return activity is "ready" or "printing" or "warmup";
    }

    private static string? CriticalDisplay(string display)
    {
        var folded = Fold(display);
        if (folded.Length == 0 || folded.Length > 180)
            return null;
        string[] keys = ["jam", "zasekn", "door open", "dvirka", "cover open", "kryt otev", "call service", "service call", "zavolejte servis"];
        return keys.Any(folded.Contains) ? "Hlášení na displeji: " + display.Trim() : null;
    }

    private static IEnumerable<DeviceProblem> ReadAlerts(IReadOnlyDictionary<string, MibBinding> byOid)
    {
        var rows = Group(byOid, Oids.Alerts);
        foreach (var (index, columns) in rows.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var text = columns.TryGetValue(8, out var description) ? Text(description.Data) : null;
            if (string.IsNullOrWhiteSpace(text))
                continue;
            var severityCode = columns.TryGetValue(2, out var severity) ? Int(severity.Data) : null;
            var severityName = severityCode == 3 ? "critical" : "warning";
            yield return new DeviceProblem("alert:" + index, severityName, text.Trim());
        }
    }

    private static List<SupplyReading> ReadSupplies(IReadOnlyDictionary<string, MibBinding> byOid)
    {
        var rows = Group(byOid, Oids.Supplies);
        if (rows.Count == 0)
            return [];

        var common = rows.Values.Any(columns => columns.TryGetValue(6, out var value) && !string.IsNullOrWhiteSpace(Text(value.Data)));
        var rfc = !common && rows.Values.Any(columns => columns.TryGetValue(5, out var value) && !string.IsNullOrWhiteSpace(Text(value.Data)));
        var descCol = rfc ? 5 : 6;
        var maxCol = rfc ? 7 : 8;
        var levelCol = rfc ? 8 : 9;
        var classCol = rfc ? 3 : 4;
        var unitCol = rfc ? 6 : 7;

        var list = new List<SupplyReading>();
        foreach (var (index, columns) in rows.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var name = columns.TryGetValue(descCol, out var desc) ? Text(desc.Data) : null;
            var level = columns.TryGetValue(levelCol, out var levelBinding) ? Int(levelBinding.Data) : null;
            var max = columns.TryGetValue(maxCol, out var maxBinding) ? Int(maxBinding.Data) : null;
            var unit = columns.TryGetValue(unitCol, out var unitBinding) ? Int(unitBinding.Data) : null;
            var supplyClass = columns.TryGetValue(classCol, out var classBinding) ? (int?)Int(classBinding.Data) : null;
            if (string.IsNullOrWhiteSpace(name) && level is null)
                continue;

            name = string.IsNullOrWhiteSpace(name) ? "Spotřební materiál " + index : name.Trim();
            var percent = unit == 19 && level is >= 0 and <= 100
                ? (int)level.Value
                : Percent(level, max);
            var (kind, color) = Classify(name, supplyClass);
            list.Add(new SupplyReading(
                index,
                Trim(name, 200) ?? name,
                kind,
                color,
                level is null ? null : (int)level.Value,
                max is null ? null : (int)max.Value,
                percent));
        }

        return list;
    }

    private static string ChooseDevice(IReadOnlyDictionary<string, MibBinding> byOid)
    {
        string? fallback = null;
        foreach (var (oid, binding) in byOid.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!oid.StartsWith(Oids.HrPrinterStatus + ".", StringComparison.Ordinal))
                continue;
            var index = oid[(Oids.HrPrinterStatus.Length + 1)..];
            if (index.Contains('.'))
                continue;
            fallback ??= index;
            var code = Int(binding.Data);
            if (code is 3 or 4 or 5)
                return index;
        }

        return fallback ?? "1";
    }

    private static Dictionary<string, Dictionary<int, MibBinding>> Group(
        IReadOnlyDictionary<string, MibBinding> byOid,
        string table)
    {
        var rows = new Dictionary<string, Dictionary<int, MibBinding>>(StringComparer.Ordinal);
        var prefix = table + ".";
        foreach (var (oid, binding) in byOid)
        {
            if (!oid.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            var rest = oid[prefix.Length..];
            var dot = rest.IndexOf('.');
            if (dot <= 0 || !int.TryParse(rest[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var column))
                continue;
            var index = rest[(dot + 1)..];
            if (index.Length == 0)
                continue;
            if (!rows.TryGetValue(index, out var columns))
            {
                columns = [];
                rows[index] = columns;
            }

            columns[column] = binding;
        }

        return rows;
    }

    private static bool Bit(byte[] data, int bit)
    {
        var index = bit / 8;
        if (index >= data.Length)
            return false;
        var mask = (byte)(0x80 >> (bit % 8));
        return (data[index] & mask) != 0;
    }

    private static string? TextAt(IReadOnlyDictionary<string, MibBinding> byOid, string oid) =>
        byOid.TryGetValue(oid, out var binding) ? EmptyToNull(Text(binding.Data)) : null;

    private static long? IntAt(IReadOnlyDictionary<string, MibBinding> byOid, string oid) =>
        byOid.TryGetValue(oid, out var binding) ? Int(binding.Data) : null;

    private static string? FirstText(IReadOnlyDictionary<string, MibBinding> byOid, string oid) =>
        byOid.TryGetValue(oid, out var binding) ? EmptyToNull(Text(binding.Data)) : null;

    private static string? FirstUnder(IReadOnlyDictionary<string, MibBinding> byOid, string prefix)
    {
        foreach (var (oid, binding) in byOid.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!oid.StartsWith(prefix + ".", StringComparison.Ordinal))
                continue;
            var text = EmptyToNull(Text(binding.Data));
            if (text is not null)
                return text;
        }

        return null;
    }

    private static bool TryFirstUnder(IReadOnlyDictionary<string, MibBinding> byOid, string prefix, out MibBinding binding)
    {
        foreach (var pair in byOid.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (pair.Key.StartsWith(prefix + ".", StringComparison.Ordinal))
            {
                binding = pair.Value;
                return true;
            }
        }

        binding = null!;
        return false;
    }

    private static string? JoinUnder(IReadOnlyDictionary<string, MibBinding> byOid, string prefix)
    {
        var lines = new List<string>();
        foreach (var (oid, binding) in byOid.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!oid.StartsWith(prefix + ".", StringComparison.Ordinal))
                continue;
            var text = EmptyToNull(Text(binding.Data));
            if (text is not null)
                lines.Add(text);
        }

        return lines.Count == 0 ? null : string.Join(" · ", lines);
    }

    private static long? MaxUnder(IReadOnlyDictionary<string, MibBinding> byOid, string prefix)
    {
        long? max = null;
        foreach (var (oid, binding) in byOid)
        {
            if (!oid.StartsWith(prefix + ".", StringComparison.Ordinal))
                continue;
            var value = Int(binding.Data);
            if (value is null or < 0)
                continue;
            max = max is null ? value : Math.Max(max.Value, value.Value);
        }

        return max;
    }

    private static string? Text(MibData data) => data switch
    {
        MibData.Text text => EmptyToNull(text.Value.Trim()),
        MibData.Raw raw => EmptyToNull(PrinterText.Decode(raw.Value)),
        MibData.Int number => number.Value.ToString(CultureInfo.InvariantCulture),
        _ => null
    };

    private static long? Int(MibData data) => data switch
    {
        MibData.Int number => number.Value,
        MibData.Text text when long.TryParse(text.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null
    };

    private static byte[]? Bytes(MibData data) => data switch
    {
        MibData.Raw raw => raw.Value,
        MibData.Text text => Encoding.Latin1.GetBytes(text.Value),
        _ => null
    };

    private static string Normalize(string oid) => oid.Trim().Trim('.');

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Trim(string? value, int max)
    {
        var text = EmptyToNull(value);
        if (text is null || text.Length <= max)
            return text;
        return text[..max];
    }

    private static string? FirstFilled(params string?[] values) => values.Select(EmptyToNull).FirstOrDefault(v => v is not null);

    internal static string Fold(string value)
    {
        var form = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(form.Length);
        foreach (var character in form)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool ContainsAny(string folded, params string[] keys) => keys.Any(folded.Contains);

    private static string ColorOf(string folded)
    {
        if (ContainsAny(folded, "cyan", "azur"))
            return "cyan";
        if (ContainsAny(folded, "magenta", "purpur"))
            return "magenta";
        if (ContainsAny(folded, "yellow", "zlut"))
            return "yellow";
        if (ContainsAny(folded, "black", "cern", " bk", "toner k", " k toner"))
            return "black";
        return "other";
    }
}

public static class PrinterText
{
    public static string Decode(byte[] raw)
    {
        var length = raw.Length;
        while (length > 0 && raw[length - 1] == 0)
            length--;
        if (length == 0)
            return "";

        var slice = raw.AsSpan(0, length);
        var controls = 0;
        foreach (var b in slice)
        {
            if (b < 32 && b is not 9 and not 10 and not 13)
                controls++;
        }

        if (controls > 0 && controls * 2 >= slice.Length)
            return "";

        var utf8 = Encoding.UTF8.GetString(slice);
        var text = utf8.Contains('\uFFFD')
            ? Encoding.GetEncoding(1250).GetString(slice)
            : utf8;
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is '\t' or '\n' or '\r' || !char.IsControl(character))
                builder.Append(character);
        }

        return builder.ToString().Trim();
    }
}
