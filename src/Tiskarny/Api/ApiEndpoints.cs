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
        var api = app.MapGroup("/api").DisableAntiforgery();

        api.MapPost("/login", LoginAsync).AllowAnonymous();
        api.MapPost("/logout", LogoutAsync).RequireAuthorization();
        api.MapGet("/summary", SummaryAsync).RequireAuthorization();
        api.MapGet("/printers", PrintersAsync).RequireAuthorization();
        api.MapGet("/printers/{id:guid}", PrinterAsync).RequireAuthorization();
        api.MapGet("/alerts", AlertsAsync).RequireAuthorization();
    }

    private static async Task<IResult> LoginAsync(
        [FromBody] LoginRequest? body,
        SettingsStore settings,
        ApiTokenService tokens,
        CancellationToken ct)
    {
        if (body is null || string.IsNullOrEmpty(body.Password))
            return Results.Json(new { error = "Zadejte heslo." }, statusCode: StatusCodes.Status400BadRequest);

        if (!Passwords.Verify(body.Password, settings.Get(SettingKeys.Password)))
            return Results.Json(new { error = "Heslo nesedí." }, statusCode: StatusCodes.Status401Unauthorized);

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

        var items = printers
            .OrderBy(Stav.Rank)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(ToListItem)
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

    private static PrinterListItemDto ToListItem(Printer printer)
    {
        var status = DisplayStatus(printer);
        var toners = Stav.MainSupplies(printer.Supplies)
            .Where(s => s.Percent is int)
            .Select(s => s.Percent!.Value)
            .ToList();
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
            toners.Count > 0 ? toners.Min() : null);
    }

    private static string DisplayStatus(Printer printer) =>
        printer.Enabled ? printer.Status : "disabled";
}
