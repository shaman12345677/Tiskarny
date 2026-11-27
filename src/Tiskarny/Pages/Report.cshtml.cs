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

        var (plain, html) = BuildEmailBodies();
        var subject = $"[Tiskárny] Spotřeba stran — {MonthTitle}";
        var result = await mailer.SendReportAsync(Recipients ?? "", subject, plain, html, settings, ct);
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

    private (string Plain, string Html) BuildEmailBodies()
    {
        var url = settings.Get(SettingKeys.PublicUrl).TrimEnd('/');
        var link = string.IsNullOrWhiteSpace(url) ? null : url + "/report?year=" + Year + "&month=" + Month;

        var plain = new StringBuilder();
        plain.AppendLine("Sledování tiskáren — spotřeba stran");
        plain.AppendLine(MonthTitle);
        plain.AppendLine();
        plain.AppendLine("Tiskárna\tUmístění\tČernobílé\tBarevné\tCelkem");
        foreach (var row in Rows)
        {
            plain.Append(row.Name).Append('\t');
            plain.Append(string.IsNullOrWhiteSpace(row.Location) ? "—" : row.Location).Append('\t');
            plain.Append(PageStats.FormatCount(row.Mono)).Append('\t');
            plain.Append(PageStats.FormatCount(row.Color)).Append('\t');
            plain.AppendLine(PageStats.FormatCount(row.Total));
        }

        plain.AppendLine();
        plain.Append("Součet\t\t");
        plain.Append(PageStats.FormatCount(SumMono)).Append('\t');
        plain.Append(PageStats.FormatCount(SumColor)).Append('\t');
        plain.AppendLine(PageStats.FormatCount(SumTotal));
        if (link is not null)
        {
            plain.AppendLine();
            plain.AppendLine(link);
        }

        var html = new StringBuilder();
        html.Append("""
            <!DOCTYPE html><html><head><meta charset="utf-8"></head>
            <body style="margin:0;padding:24px;background:#f4f1ea;font-family:-apple-system,Segoe UI,Roboto,sans-serif;color:#1c1917;">
            <div style="max-width:720px;margin:0 auto;background:#fff;border-radius:12px;padding:24px 28px;border:1px solid #e7e0d6;">
            """);
        html.Append("<h1 style=\"margin:0 0 4px;font-size:20px;letter-spacing:-0.02em;\">Spotřeba stran</h1>");
        html.Append("<p style=\"margin:0 0 18px;font-size:16px;font-weight:700;text-transform:capitalize;\">")
            .Append(System.Net.WebUtility.HtmlEncode(MonthTitle))
            .Append("</p>");
        html.Append("""
            <table style="width:100%;border-collapse:collapse;font-size:14px;">
            <thead><tr>
            <th style="text-align:left;padding:8px 6px;border-bottom:2px solid #d6d3d1;color:#78716c;font-weight:650;">Tiskárna</th>
            <th style="text-align:left;padding:8px 6px;border-bottom:2px solid #d6d3d1;color:#78716c;font-weight:650;">Umístění</th>
            <th style="text-align:right;padding:8px 6px;border-bottom:2px solid #d6d3d1;color:#78716c;font-weight:650;">Černobílé</th>
            <th style="text-align:right;padding:8px 6px;border-bottom:2px solid #d6d3d1;color:#78716c;font-weight:650;">Barevné</th>
            <th style="text-align:right;padding:8px 6px;border-bottom:2px solid #d6d3d1;color:#78716c;font-weight:650;">Celkem</th>
            </tr></thead><tbody>
            """);
        foreach (var row in Rows)
        {
            html.Append("<tr>");
            html.Append("<td style=\"padding:8px 6px;border-bottom:1px solid #e7e5e4;font-weight:600;\">")
                .Append(System.Net.WebUtility.HtmlEncode(row.Name)).Append("</td>");
            html.Append("<td style=\"padding:8px 6px;border-bottom:1px solid #e7e5e4;color:#57534e;\">")
                .Append(System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(row.Location) ? "—" : row.Location!))
                .Append("</td>");
            AppendNumCell(html, row.Mono);
            AppendNumCell(html, row.Color);
            AppendNumCell(html, row.Total);
            html.Append("</tr>");
        }

        html.Append("<tr>");
        html.Append("<td colspan=\"2\" style=\"padding:10px 6px 4px;border-top:2px solid #1c1917;font-weight:700;\">Součet</td>");
        AppendNumCell(html, SumMono, footer: true);
        AppendNumCell(html, SumColor, footer: true);
        AppendNumCell(html, SumTotal, footer: true);
        html.Append("</tr></tbody></table>");
        if (link is not null)
        {
            html.Append("<p style=\"margin:18px 0 0;font-size:13px;\"><a href=\"")
                .Append(System.Net.WebUtility.HtmlEncode(link))
                .Append("\" style=\"color:#0f766e;\">Otevřít report v prohlížeči</a></p>");
        }

        html.Append("</div></body></html>");
        return (plain.ToString().TrimEnd(), html.ToString());
    }

    private static void AppendNumCell(StringBuilder html, int? value, bool footer = false)
    {
        var style = footer
            ? "padding:10px 6px 4px;border-top:2px solid #1c1917;text-align:right;font-variant-numeric:tabular-nums;font-weight:700;white-space:nowrap;"
            : "padding:8px 6px;border-bottom:1px solid #e7e5e4;text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap;";
        html.Append("<td style=\"").Append(style).Append("\">")
            .Append(System.Net.WebUtility.HtmlEncode(PageStats.FormatCount(value)))
            .Append("</td>");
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
