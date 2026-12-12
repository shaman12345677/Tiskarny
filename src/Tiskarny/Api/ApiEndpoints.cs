using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;

namespace Tiskarny.Api;

public static class ApiEndpoints
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api")
            .DisableAntiforgery()
            .RequireAuthorization(BearerAuth.Policy);

        api.MapPost("/login", LoginAsync).AllowAnonymous();
        api.MapPost("/logout", LogoutAsync);
        api.MapGet("/summary", SummaryAsync);
        api.MapGet("/printers", PrintersAsync);
        api.MapGet("/printers/{id:guid}", PrinterAsync);
        api.MapGet("/alerts", AlertsAsync);
        api.MapPost("/devices", RegisterDeviceAsync);
        api.MapDelete("/devices", UnregisterDeviceAsync);
    }

    private static async Task<IResult> LoginAsync(
        HttpContext http,
        [FromBody] LoginRequest? body,
        SettingsStore settings,
        ApiTokenService tokens,
        LoginRateLimiter rateLimiter,
        CancellationToken ct)
    {
        if (rateLimiter.IsBlocked(http))
            return Results.Json(new { error = "Příliš mnoho pokusů. Zkuste to za 15 minut." }, statusCode: StatusCodes.Status429TooManyRequests);

        if (body is null || string.IsNullOrEmpty(body.Password))
            return Results.Json(new { error = "Zadejte heslo." }, statusCode: StatusCodes.Status400BadRequest);

        if (!Passwords.Verify(body.Password, settings.Get(SettingKeys.Password)))
        {
            rateLimiter.RegisterFailure(http);
            return Results.Json(new { error = "Heslo nesedí." }, statusCode: StatusCodes.Status401Unauthorized);
        }

        rateLimiter.RegisterSuccess(http);
        var (plain, row) = await tokens.CreateAsync("iOS", ct);
        return Results.Json(new LoginResponse(plain, row.ExpiresUtc, UpdateChecker.CurrentVersionText()));
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, ApiTokenService tokens, CancellationToken ct)
    {
        var header = http.Request.Headers.Authorization.ToString();
        var plain = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header["Bearer ".Length..].Trim()
            : null;
        await tokens.RevokeAsync(plain, ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> SummaryAsync(AppDb db, SettingsStore settings, CancellationToken ct)
    {
        var printers = await db.Printers.AsNoTracking().ToListAsync(ct);
        var active = printers.Where(p => p.Enabled).ToList();
        var seconds = Math.Clamp(settings.GetInt(SettingKeys.Interval, 60), 15, 3600);
        return Results.Json(new SummaryDto(
            active.Count(p => p.Status == "error"),
            active.Count(p => p.Status == "warning"),
            active.Count(p => p.Status == "offline"),
            printers.Count(p => !p.Enabled),
            printers.Count,
            Cas.Interval(seconds),
            UpdateChecker.CurrentVersionText()));
    }

    private static async Task<IResult> PrintersAsync(AppDb db, CancellationToken ct)
    {
        var printers = await db.Printers.AsNoTracking()
            .Include(p => p.Supplies)
            .ToListAsync(ct);

        var (year, month) = Cas.CurrentYearMonth();
        var thisMonth = await db.PageMonths.AsNoTracking()
            .Where(m => m.Year == year && m.Month == month)
            .ToDictionaryAsync(m => m.PrinterId, ct);

        var items = printers
            .OrderBy(Stav.Rank)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => ToListItem(p, thisMonth.GetValueOrDefault(p.Id)))
            .ToList();
        return Results.Json(items);
    }

    private static async Task<IResult> PrinterAsync(Guid id, AppDb db, CancellationToken ct)
    {
        var printer = await db.Printers.AsNoTracking()
            .Include(p => p.Supplies)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
        if (printer is null)
            return Results.NotFound(new { error = "Tiskárna neexistuje." });

        var alerts = await db.Alerts.AsNoTracking()
            .Where(a => a.PrinterId == id)
            .OrderByDescending(a => a.CreatedUtc)
            .Take(20)
            .ToListAsync(ct);

        var dto = new PrinterDetailDto(
            printer.Id,
            printer.Name,
            printer.Host,
            printer.Location,
            DisplayStatus(printer),
            Stav.Nazev(DisplayStatus(printer)),
            printer.Message,
            printer.Online,
            printer.Enabled,
            printer.Model,
            printer.Serial,
            printer.Display,
            printer.PageCount,
            printer.PageCountMono,
            printer.PageCountColor,
            printer.LastPollUtc,
            printer.LastSuccessUtc,
            Stav.Order(printer.Supplies).Select(s => new SupplyDto(s.Name, s.Kind, s.Color, s.Percent)).ToList(),
            alerts.Select(a => new AlertDto(a.Id, a.PrinterId, printer.Name, a.Severity, a.Message, a.CreatedUtc, a.IsRead)).ToList());
        return Results.Json(dto);
    }

    private static async Task<IResult> RegisterDeviceAsync(
        [FromBody] RegisterDeviceRequest? body,
        AppDb db,
        CancellationToken ct)
    {
        var token = NormalizeDeviceToken(body?.Token);
        if (token is null)
            return Results.Json(new { error = "Chybí push token." }, statusCode: StatusCodes.Status400BadRequest);

        var now = DateTime.UtcNow;
        var existing = await db.PushDevices.FirstOrDefaultAsync(d => d.Token == token, ct);
        if (existing is null)
        {
            db.PushDevices.Add(new PushDevice
            {
                Id = Guid.NewGuid(),
                Token = token,
                Production = body?.Production,
                CreatedUtc = now,
                LastSeenUtc = now
            });
        }
        else
        {
            existing.LastSeenUtc = now;
            if (body?.Production is bool known)
                existing.Production = known;
        }

        await db.SaveChangesAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> UnregisterDeviceAsync(
        [FromBody] RegisterDeviceRequest? body,
        AppDb db,
        CancellationToken ct)
    {
        var token = NormalizeDeviceToken(body?.Token);
        if (token is null)
            return Results.Json(new { error = "Chybí push token." }, statusCode: StatusCodes.Status400BadRequest);

        await db.PushDevices.Where(d => d.Token == token).ExecuteDeleteAsync(ct);
        return Results.Ok(new { ok = true });
    }

    private static string? NormalizeDeviceToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var token = raw.Trim().Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        return token.Length is >= 64 and <= 200 ? token : null;
    }

    private static async Task<IResult> AlertsAsync(AppDb db, [FromQuery] int? limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit ?? 50, 1, 200);
        var rows = await db.Alerts.AsNoTracking()
            .Include(a => a.Printer)
            .OrderByDescending(a => a.CreatedUtc)
            .Take(take)
            .ToListAsync(ct);

        var items = rows.Select(a => new AlertDto(
            a.Id,
            a.PrinterId,
            a.Printer?.Name ?? "?",
            a.Severity,
            a.Message,
            a.CreatedUtc,
            a.IsRead)).ToList();
        return Results.Json(items);
    }

    private static PrinterListItemDto ToListItem(Printer printer, PageMonth? monthRow = null)
    {
        var status = DisplayStatus(printer);
        var main = Stav.MainSupplies(printer.Supplies).ToList();
        var toners = main.Where(s => s.Percent is int).Select(s => s.Percent!.Value).ToList();
        var lifetime = PageStats.LifetimeText(printer.PageCount, printer.PageCountMono, printer.PageCountColor);
        var monthText = monthRow is null ? "" : PageStats.MonthUsageText(monthRow);
        return new PrinterListItemDto(
            printer.Id,
            printer.Name,
            printer.Host,
            printer.Location,
            status,
            Stav.Nazev(status),
            printer.Message,
            printer.Online,
            printer.Enabled,
            printer.LastPollUtc,
            toners.Count > 0 ? toners.Min() : null,
            printer.Model,
            printer.Display,
            main.Select(s => new SupplyDto(s.Name, s.Kind, s.Color, s.Percent)).ToList(),
            printer.PageCount,
            printer.PageCountMono,
            printer.PageCountColor,
            string.IsNullOrEmpty(lifetime) ? null : lifetime,
            string.IsNullOrEmpty(monthText) ? null : monthText);
    }

    private static string DisplayStatus(Printer printer) =>
        printer.Enabled ? printer.Status : "disabled";
}
