using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;

namespace Tiskarny.Pages;

public sealed class UdalostiModel(AppDb db) : PageModel
{
    public IReadOnlyList<PrinterAlert> Items { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Items = await db.Alerts
            .Include(a => a.Printer)
            .OrderByDescending(a => a.CreatedUtc)
            .Take(200)
            .ToListAsync(ct);
    }

    public async Task<IActionResult> OnPostPrecteneAsync(CancellationToken ct)
    {
        var unread = await db.Alerts
            .Where(a => !a.IsRead && a.Fingerprint != null && a.Fingerprint != "")
            .Select(a => new { a.PrinterId, a.Fingerprint })
            .ToListAsync(ct);

        if (unread.Count > 0)
        {
            var printerIds = unread.Select(a => a.PrinterId).Distinct().ToList();
            var printers = await db.Printers.Where(p => printerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            foreach (var group in unread.GroupBy(a => a.PrinterId))
            {
                if (!printers.TryGetValue(group.Key, out var printer))
                    continue;
                var keys = group.Select(a => a.Fingerprint).Distinct(StringComparer.Ordinal).ToArray();
                printer.NotifiedState = FingerprintSet.Add(printer.NotifiedState, keys);
            }
        }

        await db.Alerts.Where(a => !a.IsRead).ExecuteUpdateAsync(setters => setters.SetProperty(a => a.IsRead, true), ct);
        await db.SaveChangesAsync(ct);
        TempData["Ok"] = "Události jsou označené jako přečtené.";
        return RedirectToPage();
    }

    public static string Severity(string severity) => severity switch
    {
        "critical" => "Kritické",
        "warning" => "Varování",
        _ => "Informace"
    };
}
