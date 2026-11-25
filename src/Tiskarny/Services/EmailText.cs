using System.Text;
using Tiskarny.Models;

namespace Tiskarny.Services;

public static class EmailText
{
    public static (string Subject, string Body)? Compose(IReadOnlyList<RaisedAlert> alerts, string? publicUrl)
    {
        var important = alerts.Where(a => a.Severity is "warning" or "critical").ToList();
        if (important.Count == 0)
            return null;

        var printers = important.Select(a => a.PrinterName).Distinct().ToList();
        var subject = printers.Count == 1
            ? $"[Tiskárny] {printers[0]}: {important[0].Message}"
            : $"[Tiskárny] Problém u {printers.Count} tiskáren";
        if (subject.Length > 140)
            subject = subject[..137] + "...";

        var body = new StringBuilder();
        body.AppendLine("Sledování tiskáren hlásí:");
        body.AppendLine();
        foreach (var group in important.GroupBy(a => a.PrinterId))
        {
            var first = group.First();
            body.AppendLine(first.PrinterName);
            foreach (var alert in group)
                body.AppendLine("  - " + alert.Message);
            if (!string.IsNullOrWhiteSpace(publicUrl))
                body.AppendLine("  " + publicUrl.TrimEnd('/') + "/tiskarna/" + first.PrinterId);
            body.AppendLine();
        }

        return (subject, body.ToString().TrimEnd());
    }
}

public static class Czech
{
    public static string Pocet(int n, string jeden, string dva, string pet)
    {
        if (n == 1)
            return "1 " + jeden;
        if (n is >= 2 and <= 4)
            return n + " " + dva;
        return n + " " + pet;
    }
}
