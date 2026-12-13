using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;
using Tiskarny.Snmp;

namespace Tiskarny.Pages;

public sealed class PridatModel(AppDb db, SnmpProbe probe, MonitoringService monitoring, IConfiguration configuration) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public PrinterReading? Preview { get; private set; }
    public Presentation? PreviewView { get; private set; }
    public string? PreviewError { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostOveritAsync(CancellationToken ct)
    {
        if (!TryNormalize(out var error))
        {
            ModelState.AddModelError(string.Empty, error);
            return Page();
        }

        var timeout = configuration.GetValue("Snmp:TimeoutMs", 2500);
        var result = await Task.Run(() => probe.Read(Input.Host, Input.Port, Input.Community, Input.SnmpVersion, 0, timeout), ct);
        if (!result.Responded)
        {
            PreviewError = result.Failure;
            return Page();
        }

        Preview = MibParser.Parse(result.Bindings);
        PreviewView = HealthEvaluator.Present(Preview, new Thresholds(15, 5));
        return Page();
    }

    public async Task<IActionResult> OnPostUlozitAsync(CancellationToken ct)
    {
        if (!TryNormalize(out var error))
        {
            ModelState.AddModelError(string.Empty, error);
            return Page();
        }

        if (await db.Printers.AnyAsync(p => p.Host.ToLower() == Input.Host.ToLower(), ct))
        {
            ModelState.AddModelError(string.Empty, "Tiskárna s touto adresou už je v seznamu.");
            return Page();
        }

        var printer = Create();
        db.Printers.Add(printer);
        await db.SaveChangesAsync(ct);
        await monitoring.PollOneAsync(printer.Id, ct);
        return RedirectToPage("/Tiskarna", new { id = printer.Id });
    }

    private Printer Create()
    {
        var custom = !string.IsNullOrWhiteSpace(Input.Name);
        return new Printer
        {
            Id = Guid.NewGuid(),
            Host = Input.Host,
            Name = custom ? Input.Name!.Trim() : Input.Host,
            HasCustomName = custom,
            Location = string.IsNullOrWhiteSpace(Input.Location) ? null : Input.Location.Trim(),
            Community = SettingsStore.ProtectCommunity(Input.Community),
            Port = Input.Port,
            SnmpVersion = Input.SnmpVersion,
            Enabled = true,
            Status = "unknown",
            Message = "Zatím nezkontrolováno.",
            CreatedUtc = DateTime.UtcNow
        };
    }

    private bool TryNormalize(out string error)
    {
        error = "";
        Input.Host = Input.Host.Trim();
        Input.Community = string.IsNullOrWhiteSpace(Input.Community) ? "public" : Input.Community.Trim();
        if (!ModelState.IsValid)
        {
            error = "Zkontrolujte vyplněné údaje.";
            return false;
        }

        if (!HostCheck.IsValid(Input.Host))
        {
            error = "Adresa smí obsahovat jen písmena, číslice, tečky a pomlčky.";
            return false;
        }

        return true;
    }

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Zadejte IP adresu nebo jméno tiskárny.")]
        [MaxLength(255)]
        public string Host { get; set; } = "";

        [MaxLength(200)]
        public string? Name { get; set; }

        [MaxLength(200)]
        public string? Location { get; set; }

        [Required(ErrorMessage = "Zadejte SNMP community.")]
        [MaxLength(64)]
        public string Community { get; set; } = "public";

        [Range(1, 65535, ErrorMessage = "Port musí být 1 až 65535.")]
        public int Port { get; set; } = 161;

        [Range(0, 2)]
        public int SnmpVersion { get; set; }
    }
}
