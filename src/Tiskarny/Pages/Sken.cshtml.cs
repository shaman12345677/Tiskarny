using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;
using Tiskarny.Snmp;

namespace Tiskarny.Pages;

public sealed class SkenModel(AppDb db, NetworkScanner scanner, IMemoryCache cache, IConfiguration configuration) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public IReadOnlyList<string> Suggestions { get; private set; } = [];
    public IReadOnlyList<ScanRow>? Hits { get; private set; }
    public Guid? ScanId { get; private set; }

    public async Task OnGetAsync(Guid? id, CancellationToken ct)
    {
        Suggestions = IpRange.LocalSubnets();
        if (id is null)
            return;
        if (cache.Get(CacheKey(id.Value)) is not ScanCacheItem item)
        {
            TempData["Chyba"] = "Výsledek hledání už vypršel. Spusťte hledání znovu.";
            return;
        }

        ScanId = id;
        Input.Range = item.Range;
        Input.Community = item.Community;
        Input.Port = item.Port;
        Hits = await MarkAsync(item.Hits, ct);
    }

    public async Task<IActionResult> OnPostHledatAsync(CancellationToken ct)
    {
        Suggestions = IpRange.LocalSubnets();
        Input.Community = string.IsNullOrWhiteSpace(Input.Community) ? "public" : Input.Community.Trim();
        if (!ModelState.IsValid)
            return Page();
        if (!IpRange.TryParse(Input.Range, out var hosts, out var error))
        {
            ModelState.AddModelError(string.Empty, error);
            return Page();
        }

        var timeout = configuration.GetValue("Snmp:ScanTimeoutMs", 700);
        var found = await scanner.ScanAsync(hosts, Input.Port, Input.Community, timeout, ct);
        var id = Guid.NewGuid();
        cache.Set(CacheKey(id), new ScanCacheItem(Input.Range, Input.Community, Input.Port, found), TimeSpan.FromMinutes(15));
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostPridatAsync(Guid scanId, string host, CancellationToken ct)
    {
        var item = cache.Get(CacheKey(scanId)) as ScanCacheItem;
        if (item is null)
        {
            TempData["Chyba"] = "Výsledek hledání už vypršel.";
            return RedirectToPage();
        }

        var hit = item.Hits.FirstOrDefault(h => h.Host == host);
        if (hit is null)
            return RedirectToPage(new { id = scanId });
        if (!await db.Printers.AnyAsync(p => p.Host.ToLower() == host.ToLower(), ct))
        {
            db.Printers.Add(Create(hit, item));
            await db.SaveChangesAsync(ct);
            TempData["Ok"] = $"Přidáno: {hit.Name ?? hit.Host}. Stav se načte při další kontrole.";
        }

        return RedirectToPage(new { id = scanId });
    }

    public async Task<IActionResult> OnPostPridatVseAsync(Guid scanId, CancellationToken ct)
    {
        if (cache.Get(CacheKey(scanId)) is not ScanCacheItem item)
        {
            TempData["Chyba"] = "Výsledek hledání už vypršel.";
            return RedirectToPage();
        }

        var existing = await db.Printers.Select(p => p.Host.ToLower()).ToListAsync(ct);
        var known = existing.ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var hit in item.Hits)
        {
            if (!known.Add(hit.Host.ToLowerInvariant()))
                continue;
            db.Printers.Add(Create(hit, item));
            added++;
        }

        if (added > 0)
            await db.SaveChangesAsync(ct);
        TempData["Ok"] = added == 0 ? "Všechny nalezené tiskárny už v seznamu jsou." : $"Přidáno {added} tiskáren. Stav se načte při další kontrole.";
        return RedirectToPage(new { id = scanId });
    }

    private async Task<IReadOnlyList<ScanRow>> MarkAsync(IReadOnlyList<DiscoveredPrinter> hits, CancellationToken ct)
    {
        var existing = await db.Printers.Select(p => p.Host.ToLower()).ToListAsync(ct);
        var known = existing.ToHashSet(StringComparer.Ordinal);
        return hits
            .OrderBy(hit => IpKey(hit.Host))
            .Select(hit => new ScanRow(hit.Host, hit.Name, hit.Model, known.Contains(hit.Host.ToLowerInvariant())))
            .ToList();
    }

    private static uint IpKey(string host)
    {
        if (!IPAddress.TryParse(host, out var ip))
            return uint.MaxValue;
        var bytes = ip.GetAddressBytes();
        if (bytes.Length != 4)
            return uint.MaxValue;
        return (uint)((bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3]);
    }

    private static Printer Create(DiscoveredPrinter hit, ScanCacheItem item)
    {
        var name = string.IsNullOrWhiteSpace(hit.Name) ? hit.Host : hit.Name.Trim();
        return new Printer
        {
            Id = Guid.NewGuid(),
            Host = hit.Host,
            Name = name,
            HasCustomName = !string.IsNullOrWhiteSpace(hit.Name),
            Model = hit.Model,
            Community = SettingsStore.ProtectCommunity(item.Community),
            Port = item.Port,
            SnmpVersion = 2,
            Enabled = true,
            Status = "unknown",
            Message = "Zatím nezkontrolováno.",
            CreatedUtc = DateTime.UtcNow
        };
    }

    private static string CacheKey(Guid id) => "sken:" + id;

    public sealed record ScanCacheItem(string Range, string Community, int Port, IReadOnlyList<DiscoveredPrinter> Hits);
    public sealed record ScanRow(string Host, string? Name, string? Model, bool AlreadyAdded);

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Zadejte síť nebo adresy.")]
        [MaxLength(4000)]
        public string Range { get; set; } = "";

        [MaxLength(64)]
        public string? Community { get; set; } = "public";

        [Range(1, 65535)]
        public int Port { get; set; } = 161;
    }
}
