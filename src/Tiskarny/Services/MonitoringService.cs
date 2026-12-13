using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Snmp;

namespace Tiskarny.Services;

public sealed class MonitoringService(
    IServiceScopeFactory scopes,
    SnmpProbe probe,
    IConfiguration configuration,
    ILogger<MonitoringService> logger)
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> gates = new();

    public async Task PollAllAsync(CancellationToken ct)
    {
        List<Guid> ids;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            ids = await db.Printers.Where(p => p.Enabled).Select(p => p.Id).ToListAsync(ct);
        }

        var raised = new ConcurrentBag<RaisedAlert>();
        await Parallel.ForEachAsync(ids, new ParallelOptions
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = ct
        }, async (id, token) =>
        {
            try
            {
                foreach (var alert in await PollCoreAsync(id, token))
                    raised.Add(alert);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Kontrola tiskárny {PrinterId} selhala", id);
            }
        });

        if (!raised.IsEmpty)
            await NotifyAsync(raised.ToList(), ct);
        await TrimAsync(ct);
    }

    public async Task PollOneAsync(Guid id, CancellationToken ct)
    {
        var raised = await PollCoreAsync(id, ct);
        if (raised.Count > 0)
            await NotifyAsync(raised, ct);
    }

    private async Task<IReadOnlyList<RaisedAlert>> PollCoreAsync(Guid id, CancellationToken ct)
    {
        var gate = gates.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var settings = scope.ServiceProvider.GetRequiredService<SettingsStore>();
            var printer = await db.Printers.Include(p => p.Supplies).FirstOrDefaultAsync(p => p.Id == id, ct);
            if (printer is null || !printer.Enabled)
                return [];

            var thresholds = settings.Thresholds();
            var timeout = configuration.GetValue("Snmp:TimeoutMs", 2500);
            ObservedState? previous = printer.LastPollUtc is null
                ? null
                : new ObservedState(
                    printer.Online,
                    ProblemCodec.Decode(printer.ProblemState),
                    printer.Supplies.Select(ToSnapshot).ToList());

            ProbeResult probeResult;
            try
            {
                probeResult = await Task.Run(
                    () => probe.Read(printer.Host, printer.Port, SettingsStore.RevealCommunity(printer.Community), printer.SnmpVersion, printer.LastSnmpVersion, timeout),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "SNMP dotaz na {Host} spadl", printer.Host);
                probeResult = ProbeResult.Down("Tiskárna neodpovídá na SNMP.");
            }

            var reading = probeResult.Responded
                ? MibParser.Parse(probeResult.Bindings)
                : new PrinterReading(false, null, null, null, null, null, null, null, "unknown", [], []);
            var presented = HealthEvaluator.Present(reading, thresholds);
            if (!reading.Online && printer.LastSuccessUtc is DateTime last)
                presented = presented with { Message = presented.Message + " Poslední kontakt " + Cas.Pred(last) + "." };

            var current = new ObservedState(
                reading.Online,
                reading.Online ? reading.Problems : [],
                reading.Online ? reading.Supplies.Select(s => s.ToSnapshot()).ToList() : []);
            var alerts = HealthEvaluator.Diff(printer.Id, printer.Name, previous, current, thresholds);
            var previousStatus = printer.Status;

            printer.LastPollUtc = DateTime.UtcNow;
            printer.Online = reading.Online;
            printer.Status = presented.Status;
            printer.Message = Cut(presented.Message, 1000);
            printer.ProblemState = reading.Online ? ProblemCodec.Encode(reading.Problems) : "";
            if (reading.Online)
            {
                printer.LastSuccessUtc = printer.LastPollUtc;
                printer.LastSnmpVersion = probeResult.Version;
                if (!string.IsNullOrWhiteSpace(reading.Model))
                    printer.Model = reading.Model;
                if (!string.IsNullOrWhiteSpace(reading.Serial))
                    printer.Serial = reading.Serial;
                printer.Display = reading.Display;
                printer.PageCount = reading.PageCount;
                printer.PageCountMono = reading.PageCountMono;
                printer.PageCountColor = reading.PageCountColor;
                RecordMonth(db, printer, reading);
                if (!printer.HasCustomName && !string.IsNullOrWhiteSpace(reading.ReportedName))
                    printer.Name = reading.ReportedName;
                var existing = printer.Supplies.ToList();
                db.Supplies.RemoveRange(existing);
                printer.Supplies.Clear();
                foreach (var supply in reading.Supplies)
                {
                    printer.Supplies.Add(new Supply
                    {
                        Id = Guid.NewGuid(),
                        PrinterId = printer.Id,
                        SnmpIndex = supply.Index,
                        Name = supply.Name,
                        Kind = supply.Kind,
                        Color = supply.Color,
                        Level = supply.Level,
                        MaxCapacity = supply.Max,
                        Percent = supply.Percent
                    });
                }
            }

            var now = DateTime.UtcNow;
            foreach (var alert in alerts)
            {
                if (alert.Severity == "info" && !string.IsNullOrWhiteSpace(alert.Key))
                    printer.NotifiedState = FingerprintSet.Remove(printer.NotifiedState, alert.Key);

                db.Alerts.Add(new PrinterAlert
                {
                    Id = Guid.NewGuid(),
                    PrinterId = printer.Id,
                    CreatedUtc = now,
                    Severity = alert.Severity,
                    Message = Cut(alert.Message, 500),
                    Fingerprint = alert.Key ?? "",
                    IsRead = false,
                    Notified = false
                });
            }

            if (!string.Equals(previousStatus, printer.Status, StringComparison.Ordinal))
                logger.LogInformation("{Name} ({Host}): {Status}. {Message}", printer.Name, printer.Host, printer.Status, printer.Message);

            await db.SaveChangesAsync(ct);
            return alerts.Select(alert => alert with { PrinterName = printer.Name }).ToList();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task NotifyAsync(IReadOnlyList<RaisedAlert> alerts, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsStore>();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();

        var actionable = alerts.Where(a => a.Severity is "warning" or "critical").ToList();
        if (actionable.Count == 0)
            return;

        var printerIds = actionable.Select(a => a.PrinterId).Distinct().ToList();
        var printers = await db.Printers.Where(p => printerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var fresh = actionable.Where(a =>
            string.IsNullOrWhiteSpace(a.Key)
            || !printers.TryGetValue(a.PrinterId, out var printer)
            || !FingerprintSet.Contains(printer.NotifiedState, a.Key)).ToList();
        if (fresh.Count == 0)
            return;

        var summary = await BuildSummaryAsync(db, settings, ct);
        var withinWindow = MailPolicy.IsWithinSendWindow(settings);
        var mailHandled = false;
        var pushHandled = false;

        try
        {
            if (string.IsNullOrWhiteSpace(settings.Get(SettingKeys.SmtpHost)))
                mailHandled = true;
            else if (!withinWindow)
                logger.LogInformation("E-mail přeskočen — mimo povolený čas odesílání.");
            else
            {
                var mailer = scope.ServiceProvider.GetRequiredService<Mailer>();
                var result = await mailer.SendAsync(fresh, settings, ct);
                if (!result.Ok)
                    logger.LogWarning("E-mail se nepodařilo odeslat: {Detail}", result.Detail);
                else
                    mailHandled = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Odeslání e-mailu selhalo");
        }

        try
        {
            if (settings.Get(SettingKeys.ApnsEnabled, "0") != "1")
                pushHandled = true;
            else if (!withinWindow)
                logger.LogInformation("Push přeskočen — mimo povolený čas odesílání.");
            else
            {
                var apns = scope.ServiceProvider.GetRequiredService<ApnsPusher>();
                var push = await apns.SendAsync(fresh, settings, summary, ct);
                if (!push.Ok)
                    logger.LogWarning("APNs se nepodařilo odeslat: {Detail}", push.Detail);
                else
                    pushHandled = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Odeslání APNs selhalo");
        }

        if (!mailHandled && !pushHandled)
            return;

        foreach (var group in fresh.GroupBy(a => a.PrinterId))
        {
            if (!printers.TryGetValue(group.Key, out var printer))
                continue;
            var keys = group.Select(a => a.Key).Where(k => !string.IsNullOrWhiteSpace(k)).ToArray();
            if (keys.Length > 0)
                printer.NotifiedState = FingerprintSet.Add(printer.NotifiedState, keys);
        }

        var fingerprints = fresh
            .Where(a => !string.IsNullOrWhiteSpace(a.Key))
            .Select(a => a.Key)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (fingerprints.Count > 0)
        {
            await db.Alerts
                .Where(a => printerIds.Contains(a.PrinterId) && fingerprints.Contains(a.Fingerprint) && !a.Notified)
                .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.Notified, true), ct);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<Api.SummaryDto> BuildSummaryAsync(AppDb db, SettingsStore settings, CancellationToken ct)
    {
        var printers = await db.Printers.AsNoTracking().ToListAsync(ct);
        var active = printers.Where(p => p.Enabled).ToList();
        var seconds = Math.Clamp(settings.GetInt(SettingKeys.Interval, 60), 15, 3600);
        return new Api.SummaryDto(
            active.Count(p => p.Status == "error"),
            active.Count(p => p.Status == "warning"),
            active.Count(p => p.Status == "offline"),
            printers.Count(p => !p.Enabled),
            printers.Count,
            Cas.Interval(seconds),
            UpdateChecker.CurrentVersionText());
    }

    private async Task TrimAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var count = await db.Alerts.CountAsync(ct);
        if (count <= 2000)
            return;
        var oldIds = await db.Alerts.OrderBy(a => a.CreatedUtc).Take(count - 2000).Select(a => a.Id).ToListAsync(ct);
        await db.Alerts.Where(a => oldIds.Contains(a.Id)).ExecuteDeleteAsync(ct);
    }

    private static void RecordMonth(AppDb db, Printer printer, PrinterReading reading)
    {
        if (reading.PageCount is null && reading.PageCountMono is null && reading.PageCountColor is null)
            return;

        var (year, month) = Cas.CurrentYearMonth(printer.LastPollUtc);
        var row = db.PageMonths.Local.FirstOrDefault(m => m.PrinterId == printer.Id && m.Year == year && m.Month == month)
            ?? db.PageMonths.FirstOrDefault(m => m.PrinterId == printer.Id && m.Year == year && m.Month == month);
        if (row is null)
        {
            row = new PageMonth
            {
                Id = Guid.NewGuid(),
                PrinterId = printer.Id,
                Year = year,
                Month = month,
                StartTotal = reading.PageCount,
                StartMono = reading.PageCountMono,
                StartColor = reading.PageCountColor
            };
            db.PageMonths.Add(row);
        }

        row.LastTotal = reading.PageCount ?? row.LastTotal;
        row.LastMono = reading.PageCountMono ?? row.LastMono;
        row.LastColor = reading.PageCountColor ?? row.LastColor;
    }

    private static SupplySnapshot ToSnapshot(Supply supply) =>
        new(SupplyReading.KeyFor(supply.Kind, supply.SnmpIndex, supply.Name), supply.Name, supply.Kind, supply.Percent);

    private static string Cut(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";
}

public sealed class PrinterPoller(
    MonitoringService monitoring,
    IServiceScopeFactory scopes,
    ILogger<PrinterPoller> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var seconds = 60;
            try
            {
                using (var scope = scopes.CreateScope())
                    seconds = scope.ServiceProvider.GetRequiredService<SettingsStore>().GetInt(SettingKeys.Interval, 60);
                await monitoring.PollAllAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Kontrola tiskáren selhala");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 15, 3600)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
