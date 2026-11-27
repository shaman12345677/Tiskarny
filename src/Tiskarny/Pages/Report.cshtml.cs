using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;

namespace Tiskarny.Pages;

public sealed class ReportModel(AppDb db, SettingsStore settings, Mailer mailer) : PageModel
{
    [BindProperty(SupportsGet = true)]
    [Range(2020, 2100)]
    public int Year { get; set; }

    [BindProperty(SupportsGet = true)]
    [Range(1, 12)]
    public int Month { get; set; }

    [BindProperty]
    [MaxLength(500)]
    public string? Recipients { get; set; }

    public string MonthTitle { get; private set; } = "";
    public IReadOnlyList<ReportRow> Rows { get; private set; } = [];
    public int? SumMono { get; private set; }
    public int? SumColor { get; private set; }
    public int? SumTotal { get; private set; }
    public IReadOnlyList<(int Year, int Month, string Label)> MonthOptions { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        EnsurePeriod();
        Recipients ??= settings.Get(SettingKeys.SmtpTo);
        await LoadAsync(ct);
    }

    public async Task<IActionResult> OnPostOdeslatAsync(CancellationToken ct)
    {
        EnsurePeriod();
        await LoadAsync(ct);

        if (string.IsNullOrWhiteSpace(settings.Get(SettingKeys.SmtpHost)))
        {
            TempData["Chyba"] = "Nejdřív nastavte SMTP v Nastavení.";
            return RedirectToPage(new { Year, Month });
        }

        var body = BuildEmailBody();
        var subject = $"[Tiskárny] Spotřeba stran — {MonthTitle}";
        var result = await mailer.SendReportAsync(Recipients ?? "", subject, body, settings, ct);
        if (result.Ok)
            TempData["Ok"] = result.Detail;
        else
            TempData["Chyba"] = result.Detail;
        return Redirect($"/report?year={Year}&month={Month}#odeslat");
    }

    private void EnsurePeriod()
    {
        if (Year is < 2020 or > 2100 || Month is < 1 or > 12)
        {
            var (y, m) = PageStats.PreviousYearMonth();
            Year = y;
            Month = m;
        }

        MonthTitle = PageStats.MonthLabel(Year, Month);
        MonthOptions = BuildMonthOptions();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var printers = await db.Printers.AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync(ct);
        var months = await db.PageMonths.AsNoTracking()
            .Where(m => m.Year == Year && m.Month == Month)
            .ToDictionaryAsync(m => m.PrinterId, ct);

        var rows = new List<ReportRow>();
        int? sumMono = null, sumColor = null, sumTotal = null;
        foreach (var printer in printers)
        {
            months.TryGetValue(printer.Id, out var month);
            var (mono, color, total) = PageStats.MonthCounts(month);
            rows.Add(new ReportRow(printer.Id, printer.Name, printer.Location, mono, color, total));
            sumMono = Add(sumMono, mono);
            sumColor = Add(sumColor, color);
            sumTotal = Add(sumTotal, total);
        }

        Rows = rows;
        SumMono = sumMono;
        SumColor = sumColor;
        SumTotal = sumTotal;
    }

    private string BuildEmailBody()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Sledování tiskáren — spotřeba stran");
        sb.AppendLine(MonthTitle);
        sb.AppendLine(new string('-', 48));
        foreach (var row in Rows)
        {
            sb.Append(row.Name);
            if (!string.IsNullOrWhiteSpace(row.Location))
                sb.Append(" (").Append(row.Location).Append(')');
            sb.AppendLine();
            sb.Append("  čb: ").Append(PageStats.FormatCount(row.Mono));
            sb.Append(" · barevně: ").Append(PageStats.FormatCount(row.Color));
            sb.Append(" · celkem: ").Append(PageStats.FormatCount(row.Total));
            sb.AppendLine();
        }

        sb.AppendLine(new string('-', 48));
        sb.Append("Součet čb: ").AppendLine(PageStats.FormatCount(SumMono));
        sb.Append("Součet barevně: ").AppendLine(PageStats.FormatCount(SumColor));
        sb.Append("Součet celkem: ").AppendLine(PageStats.FormatCount(SumTotal));
        var url = settings.Get(SettingKeys.PublicUrl).TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(url))
        {
            sb.AppendLine();
            sb.AppendLine(url + "/report?year=" + Year + "&month=" + Month);
        }

        return sb.ToString().TrimEnd();
    }

    private static int? Add(int? acc, int? value)
    {
        if (value is null)
            return acc;
        return (acc ?? 0) + value.Value;
    }

    private static List<(int Year, int Month, string Label)> BuildMonthOptions()
    {
        var (cy, cm) = Cas.CurrentYearMonth();
        var cursor = new DateTime(cy, cm, 1);
        var list = new List<(int, int, string)>();
        for (var i = 0; i < 24; i++)
        {
            var d = cursor.AddMonths(-i);
            list.Add((d.Year, d.Month, PageStats.MonthLabel(d.Year, d.Month)));
        }

        return list;
    }

    public sealed record ReportRow(
        Guid Id,
        string Name,
        string? Location,
        int? Mono,
        int? Color,
        int? Total);
}
