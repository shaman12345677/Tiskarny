using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;

namespace Tiskarny.Pages;

public sealed class TiskarnaModel(AppDb db, MonitoringService monitoring) : PageModel
{
    public Printer Item { get; private set; } = null!;
    public IReadOnlyList<PrinterAlert> Recent { get; private set; } = [];
    public IReadOnlyList<PageMonth> Months { get; private set; } = [];

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct) =>
        await LoadAsync(id, ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostObnovitAsync(Guid id, CancellationToken ct)
    {
        if (!await db.Printers.AnyAsync(p => p.Id == id, ct))
            return NotFound();
        await monitoring.PollOneAsync(id, ct);
        TempData["Ok"] = "Kontrola dokončena.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostUlozitAsync(Guid id, CancellationToken ct)
    {
        var printer = await db.Printers.Include(p => p.Supplies).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (printer is null)
            return NotFound();

        Input.Host = Input.Host.Trim();
        Input.Community = string.IsNullOrWhiteSpace(Input.Community) ? "public" : Input.Community.Trim();
        if (!ModelState.IsValid || !HostCheck.IsValid(Input.Host))
        {
            ModelState.AddModelError(string.Empty, "Zkontrolujte adresu a ostatní údaje.");
            Item = printer;
            Recent = await RecentOf(id, ct);
            Months = await MonthsOf(id, ct);
            return Page();
        }

        var duplicate = await db.Printers.AnyAsync(p => p.Id != id && p.Host.ToLower() == Input.Host.ToLower(), ct);
        if (duplicate)
        {
            ModelState.AddModelError(string.Empty, "Jiná tiskárna už tuto adresu používá.");
            Item = printer;
            Recent = await RecentOf(id, ct);
            Months = await MonthsOf(id, ct);
            return Page();
        }

        var name = (Input.Name ?? "").Trim();
        printer.HasCustomName = name.Length > 0;
        printer.Name = name.Length > 0 ? name : Input.Host;
        printer.Location = string.IsNullOrWhiteSpace(Input.Location) ? null : Input.Location.Trim();
        printer.Host = Input.Host;
        printer.Community = SettingsStore.ProtectCommunity(Input.Community);
        printer.Port = Input.Port;
        printer.SnmpVersion = Input.SnmpVersion;
        printer.Enabled = Input.Enabled;
        await db.SaveChangesAsync(ct);
        TempData["Ok"] = "Údaje jsou uložené.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostSmazatAsync(Guid id, string? potvrdit, CancellationToken ct)
    {
        if (potvrdit != "ano")
            return RedirectToPage(new { id });
        var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (printer is null)
            return NotFound();
        db.Printers.Remove(printer);
        await db.SaveChangesAsync(ct);
        TempData["Ok"] = "Tiskárna byla smazána.";
        return RedirectToPage("/Index");
    }

    private async Task<bool> LoadAsync(Guid id, CancellationToken ct)
    {
        var printer = await db.Printers.Include(p => p.Supplies).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (printer is null)
            return false;
        Item = printer;
        Recent = await RecentOf(id, ct);
        Months = await MonthsOf(id, ct);
        Input = new InputModel
        {
            Name = printer.HasCustomName ? printer.Name : "",
            Location = printer.Location,
            Host = printer.Host,
            Community = SettingsStore.RevealCommunity(printer.Community),
            Port = printer.Port,
            SnmpVersion = printer.SnmpVersion,
            Enabled = printer.Enabled
        };
        return true;
    }

    private async Task<List<PrinterAlert>> RecentOf(Guid id, CancellationToken ct) =>
        await db.Alerts.Where(a => a.PrinterId == id).OrderByDescending(a => a.CreatedUtc).Take(12).ToListAsync(ct);

    private async Task<List<PageMonth>> MonthsOf(Guid id, CancellationToken ct) =>
        await db.PageMonths
            .Where(m => m.PrinterId == id)
            .OrderByDescending(m => m.Year)
            .ThenByDescending(m => m.Month)
            .Take(12)
            .ToListAsync(ct);

    public sealed class InputModel
    {
        [MaxLength(200)]
        public string? Name { get; set; }

        [MaxLength(200)]
        public string? Location { get; set; }

        [Required(ErrorMessage = "Zadejte adresu.")]
        [MaxLength(255)]
        public string Host { get; set; } = "";

        [Required(ErrorMessage = "Zadejte SNMP community.")]
        [MaxLength(64)]
        public string Community { get; set; } = "public";

        [Range(1, 65535)]
        public int Port { get; set; } = 161;

        [Range(0, 2)]
        public int SnmpVersion { get; set; }

        public bool Enabled { get; set; } = true;
    }
}
