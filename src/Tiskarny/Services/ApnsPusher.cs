using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Api;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Security;

namespace Tiskarny.Services;

public sealed class ApnsPusher(IServiceScopeFactory scopes, ILogger<ApnsPusher> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient http = new()
    {
        DefaultRequestVersion = HttpVersion.Version20,
        DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        Timeout = TimeSpan.FromSeconds(20)
    };

    private readonly object jwtGate = new();
    private string? cachedJwt;
    private DateTimeOffset jwtExpires = DateTimeOffset.MinValue;
    private string? cachedKeyFingerprint;

    public async Task<(bool Ok, string Detail)> SendAsync(
        IReadOnlyList<RaisedAlert> alerts,
        SettingsStore settings,
        SummaryDto summary,
        CancellationToken ct,
        bool ignoreFilters = false)
    {
        if (settings.Get(SettingKeys.ApnsEnabled, "0") != "1")
            return (true, "APNs je vypnuté.");

        if (!ignoreFilters && !MailPolicy.IsWithinSendWindow(settings))
            return (true, "Mimo povolený čas odesílání — push se neodeslal.");

        var filtered = ignoreFilters ? alerts : MailPolicy.FilterForMail(alerts, settings);
        var important = filtered.Where(a => a.Severity is "warning" or "critical").ToList();
        if (important.Count == 0)
            return (true, "");

        var creds = BundledApns.Resolve(settings.Get);
        if (creds is null)
            return (false, "Chybí App Store APNs balíček (apns.sealed) i ruční Key ID / Team ID / .p8.");

        List<DeviceTarget> devices;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            devices = await db.PushDevices.AsNoTracking()
                .Select(d => new DeviceTarget(d.Token, d.Production))
                .ToListAsync(ct);
        }

        if (devices.Count == 0)
            return (true, "Žádné registrované iPhony.");

        string jwt;
        try
        {
            jwt = CreateJwt(creds.TeamId, creds.KeyId, creds.P8);
        }
        catch (Exception ex)
        {
            return (false, "Neplatný APNs .p8 klíč: " + ex.Message);
        }

        var composed = EmailText.Compose(important, settings.Get(SettingKeys.PublicUrl));
        var body = composed?.Subject.Replace("[Tiskárny] ", "", StringComparison.Ordinal) ?? "Nový problém u tiskáren";

        var problems = important
            .GroupBy(a => a.PrinterId)
            .Select(g =>
            {
                var first = g.First();
                var status = MapStatus(first);
                return new
                {
                    id = first.PrinterId,
                    name = first.PrinterName,
                    host = "",
                    location = (string?)null,
                    status,
                    statusLabel = Stav.Nazev(status),
                    message = string.Join(" · ", g.Select(x => x.Message).Distinct()),
                    online = status != "offline",
                    enabled = true,
                    lastPollUtc = (DateTime?)null,
                    lowestTonerPercent = (int?)null
                };
            })
            .Take(5)
            .ToList();

        var firstProblemId = problems.FirstOrDefault()?.id;

        var payload = new Dictionary<string, object?>
        {
            ["aps"] = new Dictionary<string, object?>
            {
                ["alert"] = new Dictionary<string, string>
                {
                    ["title"] = "Tiskárny",
                    ["body"] = body
                },
                ["sound"] = "default",
                ["content-available"] = 1
            },
            ["tiskarny"] = new Dictionary<string, object?>
            {
                ["errors"] = summary.Errors,
                ["warnings"] = summary.Warnings,
                ["offline"] = summary.Offline,
                ["paused"] = summary.Paused,
                ["total"] = summary.Total,
                ["intervalText"] = summary.IntervalText,
                ["appVersion"] = summary.AppVersion,
                ["problems"] = problems,
                ["screen"] = firstProblemId is null ? "alerts" : "printer",
                ["printerId"] = firstProblemId
            }
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var ok = 0;
        var fail = 0;
        string? lastError = null;
        foreach (var device in devices)
        {
            ct.ThrowIfCancellationRequested();
            var result = await SendToDeviceAsync(device, creds.BundleId, jwt, json, ct);
            if (result.Ok)
                ok++;
            else
            {
                fail++;
                lastError = result.Detail;
            }
        }

        logger.LogInformation("APNs: odesláno {Ok}, selhalo {Fail}, zařízení {Total}", ok, fail, devices.Count);
        if (fail == 0)
            return (true, $"Push odeslán na {ok} zařízení.");
        var hint = string.IsNullOrWhiteSpace(lastError) ? "" : " " + lastError;
        return (ok > 0, $"Push: OK {ok}, chyba {fail}.{hint}");
    }

    private async Task<(bool Ok, string Detail)> SendToDeviceAsync(
        DeviceTarget device, string bundleId, string jwt, string json, CancellationToken ct)
    {
        var order = HostOrder(device.Production);
        string? lastDetail = null;
        foreach (var production in order)
        {
            var host = production ? "https://api.push.apple.com" : "https://api.sandbox.push.apple.com";
            var result = await SendOneAsync(host, bundleId, jwt, device.Token, json, ct);
            if (result.Status == SendStatus.Ok)
            {
                if (device.Production != production)
                    await RememberEnvironmentAsync(device.Token, production, ct);
                return (true, "");
            }

            lastDetail = result.Detail;
            // BadDeviceToken často = špatné prostředí — zkus druhý host, token nesmazávej.
            if (result.Status == SendStatus.BadToken && order.Count > 1 && production == order[0])
                continue;

            if (result.Status == SendStatus.Unregistered)
            {
                await RemoveTokenAsync(device.Token, ct);
                return (false, lastDetail ?? "Token už není platný.");
            }

            // Oba hosty BadDeviceToken → smazat.
            if (result.Status == SendStatus.BadToken && production == order[^1])
            {
                await RemoveTokenAsync(device.Token, ct);
                return (false, lastDetail ?? "Neplatný token (sandbox vs production?).");
            }

            return (false, lastDetail ?? "APNs chyba.");
        }

        return (false, lastDetail ?? "APNs chyba.");
    }

    private static List<bool> HostOrder(bool? known)
    {
        if (known == true)
            return [true];
        if (known == false)
            return [false];
        // Neznámé: App Store default + Xcode fallback.
        return [true, false];
    }

    private async Task RememberEnvironmentAsync(string token, bool production, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            await db.PushDevices
                .Where(d => d.Token == token)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Production, production), ct);
            logger.LogInformation("APNs: token …{Tail} označen jako {Env}",
                token.Length > 8 ? token[^8..] : token,
                production ? "production" : "sandbox");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Nepodařilo se uložit APNs prostředí tokenu");
        }
    }

    private async Task<(SendStatus Status, string Detail)> SendOneAsync(
        string host, string bundleId, string jwt, string token, string json, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{host}/3/device/{token}")
            {
                Version = HttpVersion.Version20,
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("bearer", jwt);
            request.Headers.TryAddWithoutValidation("apns-topic", bundleId);
            request.Headers.TryAddWithoutValidation("apns-push-type", "alert");
            request.Headers.TryAddWithoutValidation("apns-priority", "10");
            // Store-and-forward ~6 h, když je telefon offline.
            var expiration = DateTimeOffset.UtcNow.AddHours(6).ToUnixTimeSeconds().ToString();
            request.Headers.TryAddWithoutValidation("apns-expiration", expiration);

            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
                return (SendStatus.Ok, "");

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var reason = TryReadReason(responseBody);
            var env = host.Contains("sandbox", StringComparison.OrdinalIgnoreCase) ? "sandbox" : "production";
            logger.LogWarning("APNs {Status} ({Env}) pro token …{Tail}: {Body}",
                (int)response.StatusCode,
                env,
                token.Length > 8 ? token[^8..] : token,
                responseBody);

            var detail = string.IsNullOrEmpty(reason)
                ? $"HTTP {(int)response.StatusCode} ({env})"
                : $"{reason} ({env})";

            if (response.StatusCode == HttpStatusCode.Gone
                || string.Equals(reason, "Unregistered", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, "ExpiredToken", StringComparison.OrdinalIgnoreCase))
                return (SendStatus.Unregistered, detail);

            if (response.StatusCode == HttpStatusCode.BadRequest
                || string.Equals(reason, "BadDeviceToken", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, "DeviceTokenNotForTopic", StringComparison.OrdinalIgnoreCase))
                return (SendStatus.BadToken, detail);

            return (SendStatus.Error, detail);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "APNs odeslání selhalo");
            return (SendStatus.Error, ex.Message);
        }
    }

    private static string TryReadReason(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("reason", out var reason))
                return reason.GetString() ?? "";
        }
        catch
        {
        }

        return "";
    }

    private async Task RemoveTokenAsync(string token, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            await db.PushDevices.Where(d => d.Token == token).ExecuteDeleteAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Nepodařilo se smazat neplatný push token");
        }
    }

    private string CreateJwt(string teamId, string keyId, string p8Pem)
    {
        var fingerprint = $"{teamId}:{keyId}:{p8Pem.Length}:{p8Pem.GetHashCode()}";
        lock (jwtGate)
        {
            if (cachedJwt is not null && jwtExpires > DateTimeOffset.UtcNow.AddMinutes(5)
                && cachedKeyFingerprint == fingerprint)
                return cachedJwt;
        }

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(NormalizePem(p8Pem));

        var headerJson = $"{{\"alg\":\"ES256\",\"kid\":\"{Escape(keyId)}\"}}";
        var payloadJson = $"{{\"iss\":\"{Escape(teamId)}\",\"iat\":{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}}";
        var header = Base64Url(Encoding.UTF8.GetBytes(headerJson));
        var payload = Base64Url(Encoding.UTF8.GetBytes(payloadJson));
        var unsigned = header + "." + payload;
        var signature = ecdsa.SignData(Encoding.UTF8.GetBytes(unsigned), HashAlgorithmName.SHA256);
        var jwt = unsigned + "." + Base64Url(signature);

        lock (jwtGate)
        {
            cachedJwt = jwt;
            jwtExpires = DateTimeOffset.UtcNow.AddMinutes(50);
            cachedKeyFingerprint = fingerprint;
        }

        return jwt;
    }

    private static string NormalizePem(string p8)
    {
        var text = p8.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
        if (!text.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal))
        {
            var compact = text.Replace(" ", "", StringComparison.Ordinal)
                .Replace("\r", "", StringComparison.Ordinal)
                .Replace("\n", "", StringComparison.Ordinal);
            text = "-----BEGIN PRIVATE KEY-----\n" + compact + "\n-----END PRIVATE KEY-----";
        }

        return text;
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string MapStatus(RaisedAlert alert)
    {
        if (alert.Category == MailPolicy.CategoryOffline)
            return "offline";
        return alert.Severity == "critical" ? "error" : "warning";
    }

    private sealed record DeviceTarget(string Token, bool? Production);

    private enum SendStatus
    {
        Ok,
        BadToken,
        Unregistered,
        Error
    }
}
