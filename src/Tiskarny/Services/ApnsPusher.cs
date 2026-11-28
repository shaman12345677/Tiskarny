using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tiskarny.Api;
using Tiskarny.Data;
using Tiskarny.Models;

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

        var keyId = settings.Get(SettingKeys.ApnsKeyId).Trim();
        var teamId = settings.Get(SettingKeys.ApnsTeamId).Trim();
        var bundleId = settings.Get(SettingKeys.ApnsBundleId, "cz.samek.tiskarny").Trim();
        var p8 = settings.Get(SettingKeys.ApnsKeyP8).Trim();
        if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(teamId) || string.IsNullOrWhiteSpace(p8))
            return (false, "Vyplňte APNs Key ID, Team ID a obsah .p8 klíče.");

        List<string> tokens;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            tokens = await db.PushDevices.AsNoTracking().Select(d => d.Token).ToListAsync(ct);
        }

        if (tokens.Count == 0)
            return (true, "Žádné registrované iPhony.");

        string jwt;
        try
        {
            jwt = CreateJwt(teamId, keyId, p8);
        }
        catch (Exception ex)
        {
            return (false, "Neplatný APNs .p8 klíč: " + ex.Message);
        }

        var production = settings.Get(SettingKeys.ApnsProduction, "0") == "1";
        var host = production ? "https://api.push.apple.com" : "https://api.sandbox.push.apple.com";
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
                ["content-available"] = 1,
                ["mutable-content"] = 1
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
                ["problems"] = problems
            }
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var ok = 0;
        var fail = 0;
        foreach (var token in tokens)
        {
            ct.ThrowIfCancellationRequested();
            var result = await SendOneAsync(host, bundleId, jwt, token, json, ct);
            if (result == SendResult.Ok)
                ok++;
            else
                fail++;
            if (result == SendResult.BadToken)
                await RemoveTokenAsync(token, ct);
        }

        logger.LogInformation("APNs: odesláno {Ok}, selhalo {Fail}, zařízení {Total}", ok, fail, tokens.Count);
        return fail == 0
            ? (true, $"Push odeslán na {ok} zařízení.")
            : (ok > 0, $"Push: OK {ok}, chyba {fail}.");
    }

    private async Task<SendResult> SendOneAsync(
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
            request.Headers.TryAddWithoutValidation("apns-expiration", "0");

            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
                return SendResult.Ok;

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("APNs {Status} pro token …{Tail}: {Body}",
                (int)response.StatusCode,
                token.Length > 8 ? token[^8..] : token,
                responseBody);

            if (response.StatusCode is HttpStatusCode.Gone or HttpStatusCode.BadRequest)
                return SendResult.BadToken;
            return SendResult.Error;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "APNs odeslání selhalo");
            return SendResult.Error;
        }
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

    private enum SendResult
    {
        Ok,
        BadToken,
        Error
    }
}
