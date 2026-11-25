using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;

namespace Tiskarny.Pages;

public sealed class IndexModel(AppDb db, SettingsStore settings, MonitoringService monitoring) : PageModel
{
    public IReadOnlyList<Printer> Printers { get; private set; } = [];
    public IReadOnlyDictionary<Guid, PageMonth> ThisMonth { get; private set; } =
        new Dictionary<Guid, PageMonth>();
    public int Errors { get; private set; }
    public int Warnings { get; private set; }
    public int Offline { get; private set; }
    public int Paused { get; private set; }
    public string IntervalText { get; private set; } = "";

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostObnovitAsync(Guid id, CancellationToken ct)
    {
        if (!await db.Printers.AnyAsync(p => p.Id == id, ct))
            return NotFound();
        await monitoring.PollOneAsync(id, ct);
        TempData["Ok"] = "Kontrola dokončena.";
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        var printers = await db.Printers.Include(p => p.Supplies).ToListAsync();
        Printers = printers
            .OrderBy(Stav.Rank)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var (year, month) = Cas.CurrentYearMonth();
        ThisMonth = await db.PageMonths
            .Where(m => m.Year == year && m.Month == month)
            .ToDictionaryAsync(m => m.PrinterId);
        var active = Printers.Where(p => p.Enabled).ToList();
        Errors = active.Count(p => p.Status == "error");
        Warnings = active.Count(p => p.Status == "warning");
        Offline = active.Count(p => p.Status == "offline");
        Paused = Printers.Count(p => !p.Enabled);
        IntervalText = Cas.Interval(Math.Clamp(settings.GetInt(SettingKeys.Interval, 60), 15, 3600));
    }
}
