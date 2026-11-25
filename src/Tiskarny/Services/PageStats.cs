using Tiskarny.Models;

namespace Tiskarny.Services;

public static class PageStats
{
    public static int? Printed(int? start, int? last)
    {
        if (start is null || last is null)
            return null;
        var delta = last.Value - start.Value;
        return delta < 0 ? null : delta;
    }

    public static string LifetimeText(int? total, int? mono, int? color)
    {
        if (mono is int m && color is int c)
        {
            var parts = new List<string>
            {
                m.ToString("N0", Cas.Cs) + " čb",
                c.ToString("N0", Cas.Cs) + " barevně"
            };
            if (total is int t)
                parts.Add(t.ToString("N0", Cas.Cs) + " celkem");
            return string.Join(" · ", parts);
        }

        if (total is int pages)
            return pages.ToString("N0", Cas.Cs) + " stran";
        if (mono is int onlyMono)
            return onlyMono.ToString("N0", Cas.Cs) + " čb";
        if (color is int onlyColor)
            return onlyColor.ToString("N0", Cas.Cs) + " barevně";
        return "";
    }

    public static string MonthUsageText(PageMonth month)
    {
        var total = Printed(month.StartTotal, month.LastTotal);
        var mono = Printed(month.StartMono, month.LastMono);
        var color = Printed(month.StartColor, month.LastColor);
        if (mono is int && color is int)
            return LifetimeText(total, mono, color);
        if (total is int pages)
            return pages.ToString("N0", Cas.Cs) + " stran";
        return LifetimeText(total, mono, color);
    }

    public static string MonthLabel(int year, int month) =>
        new DateTime(year, month, 1).ToString("MMMM yyyy", Cas.Cs);
}
