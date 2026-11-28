using Tiskarny.Models;

namespace Tiskarny.Services;

public static class SupplyBand
{
    public static string Of(SupplySnapshot supply, Thresholds thresholds)
    {
        if (supply.Percent is not int percent)
            return "unknown";

        var warning = Math.Clamp(thresholds.WarningPercent, 2, 80);
        var critical = Math.Clamp(thresholds.CriticalPercent, 1, Math.Max(1, warning - 1));
        if (supply.Kind == "waste")
        {
            if (percent >= 100 - critical)
                return "critical";
            if (percent >= 100 - warning)
                return "warning";
            return "ok";
        }

        if (percent <= critical)
            return "critical";
        if (percent <= warning)
            return "warning";
        return "ok";
    }

    public static string Message(SupplySnapshot supply, string band)
    {
        var percent = supply.Percent ?? 0;
        if (supply.Kind == "waste")
        {
            return band == "critical"
                ? $"Odpadní nádoba je plná: {supply.Name} ({percent} %)"
                : $"Odpadní nádoba se plní: {supply.Name} ({percent} %)";
        }

        if (band == "critical")
        {
            return supply.Kind switch
            {
                "drum" => $"Konec životnosti: {supply.Name} ({percent} %)",
                "fuser" => $"Konec životnosti: {supply.Name} ({percent} %)",
                _ => $"Téměř prázdné: {supply.Name} ({percent} %)"
            };
        }

        return supply.Kind switch
        {
            "drum" => $"Opotřebení: {supply.Name} ({percent} %)",
            "fuser" => $"Opotřebení: {supply.Name} ({percent} %)",
            _ => $"Málo: {supply.Name} ({percent} %)"
        };
    }

    public static string Recovered(SupplySnapshot supply) => supply.Kind switch
    {
        "waste" => $"Odpadní nádoba je v pořádku: {supply.Name}",
        "drum" or "fuser" => $"V pořádku: {supply.Name}",
        _ => $"Doplněno: {supply.Name} ({supply.Percent} %)"
    };
}

public static class HealthEvaluator
{
    public static Presentation Present(PrinterReading reading, Thresholds thresholds)
    {
        if (!reading.Online)
            return new Presentation("offline", "Tiskárna neodpovídá na SNMP.");

        var notes = SupplyNotes(reading.Supplies, thresholds);
        var problems = Relevant(reading.Problems, notes);

        if (reading.Activity == "unknown" && problems.Count == 0 && reading.Supplies.Count == 0)
            return new Presentation("unknown", "SNMP odpovídá, ale tiskárna neposlala stav ani toner.");

        var status = "ready";
        if (problems.Any(p => p.Severity == "critical") || notes.Any(n => n.Severity == "critical"))
            status = "error";
        else if (problems.Count > 0 || notes.Count > 0)
            status = "warning";
        else if (reading.Activity is "printing" or "warmup")
            status = reading.Activity;

        var parts = new List<string>();
        if (reading.Activity == "printing")
            parts.Add("Tiskne");
        else if (reading.Activity == "warmup" && status != "error")
            parts.Add("Zahřívá se");

        parts.AddRange(problems.Select(p => p.Message));
        parts.AddRange(notes.Select(n => n.Text));
        if (parts.Count == 0)
            parts.Add("Připravena");

        return new Presentation(status, string.Join(" · ", parts.Distinct()));
    }

    public static IReadOnlyList<RaisedAlert> Diff(
        Guid printerId,
        string printerName,
        ObservedState? previous,
        ObservedState current,
        Thresholds thresholds)
    {
        var alerts = new List<RaisedAlert>();
        void Add(string severity, string message, string key, string? supplyKind = null) =>
            alerts.Add(new RaisedAlert(
                printerId,
                printerName,
                severity,
                message,
                key,
                MailPolicy.CategoryOf(severity, key, supplyKind)));

        if (!current.Online)
        {
            if (previous is null || previous.Online)
                Add("critical", "Tiskárna neodpovídá na SNMP.", "offline");
            return alerts;
        }

        if (previous is { Online: false })
            Add("info", "Tiskárna je opět dostupná.", "online");

        var hadBaseline = previous is { Online: true };
        var oldProblems = Relevant(hadBaseline ? previous!.Problems : [], SupplyNotesFromSnapshots(hadBaseline ? previous!.Supplies : [], thresholds));
        var newProblems = Relevant(current.Problems, SupplyNotesFromSnapshots(current.Supplies, thresholds));
        var oldKeys = oldProblems.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var problem in newProblems.Where(p => !oldKeys.Contains(p.Key)))
            Add(problem.Severity == "critical" ? "critical" : "warning", problem.Message, problem.Key);

        if (hadBaseline)
        {
            var newKeys = newProblems.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var problem in oldProblems.Where(p => !newKeys.Contains(p.Key)))
                Add("info", "Skončil stav: " + problem.Message, problem.Key);
        }

        var oldSupplies = hadBaseline
            ? previous!.Supplies.GroupBy(s => s.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal)
            : [];

        foreach (var supply in current.Supplies)
        {
            var band = SupplyBand.Of(supply, thresholds);
            var oldBand = oldSupplies.TryGetValue(supply.Key, out var previousSupply)
                ? SupplyBand.Of(previousSupply, thresholds)
                : "ok";
            var rank = Rank(band);
            var oldRank = Rank(oldBand);
            if (rank > oldRank && rank > 0)
                Add(band == "critical" ? "critical" : "warning", SupplyBand.Message(supply, band), supply.Key, supply.Kind);
            else if (hadBaseline && oldRank > 0 && band == "ok")
                Add("info", SupplyBand.Recovered(supply), supply.Key, supply.Kind);
        }

        return alerts;
    }

    private static List<(string Severity, string Text, string Kind)> SupplyNotes(
        IReadOnlyList<SupplyReading> supplies,
        Thresholds thresholds) =>
        SupplyNotesFromSnapshots(supplies.Select(s => s.ToSnapshot()).ToList(), thresholds);

    private static List<(string Severity, string Text, string Kind)> SupplyNotesFromSnapshots(
        IReadOnlyList<SupplySnapshot> supplies,
        Thresholds thresholds)
    {
        var notes = new List<(string Severity, string Text, string Kind)>();
        foreach (var supply in supplies)
        {
            var band = SupplyBand.Of(supply, thresholds);
            if (band is "warning" or "critical")
                notes.Add((band, SupplyBand.Message(supply, band), supply.Kind));
        }

        return notes;
    }

    private static List<DeviceProblem> Relevant(
        IReadOnlyList<DeviceProblem> problems,
        List<(string Severity, string Text, string Kind)> notes)
    {
        if (!notes.Any(n => n.Kind == "toner"))
            return problems.ToList();
        return problems.Where(p => p.Key is not "lowToner" and not "noToner").ToList();
    }

    private static int Rank(string band) => band switch
    {
        "warning" => 1,
        "critical" => 2,
        _ => 0
    };
}
