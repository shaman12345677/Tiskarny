using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tiskarny.Security;

public sealed record ApnsCredentials(
    string KeyId,
    string TeamId,
    string BundleId,
    string P8,
    bool Production,
    bool FromBundle);

/// <summary>
/// APNs údaje. Soubor <c>apns.sealed</c> se do gitu nedává — CI ho při release
/// vyrobí ze GitHub Secrets a přibalí vedle EXE, aby push fungoval všem instalacím.
/// Ruční Key/Team/.p8 v Nastavení zůstává jako fallback.
/// </summary>
public static class BundledApns
{
    public const string DefaultBundleId = "cz.samek.tiskarny";

    private static readonly Lazy<ApnsCredentials?> Cached = new(LoadLocalFile);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static bool IsAvailable => Cached.Value is not null;

    public static ApnsCredentials? TryGet() => Cached.Value;

    /// <summary>
    /// Lokální soubor (pokud existuje) má přednost, jinak ruční Key/Team/.p8 z nastavení.
    /// </summary>
    public static ApnsCredentials? Resolve(Func<string, string, string> getSetting)
    {
        var local = TryGet();
        if (local is not null)
            return local;

        var keyId = getSetting(Data.SettingKeys.ApnsKeyId, "").Trim();
        var teamId = getSetting(Data.SettingKeys.ApnsTeamId, "").Trim();
        var p8 = getSetting(Data.SettingKeys.ApnsKeyP8, "").Trim();
        var bundleId = getSetting(Data.SettingKeys.ApnsBundleId, DefaultBundleId).Trim();
        if (string.IsNullOrWhiteSpace(bundleId))
            bundleId = DefaultBundleId;
        var production = getSetting(Data.SettingKeys.ApnsProduction, "1") == "1";

        if (!string.IsNullOrWhiteSpace(keyId) && !string.IsNullOrWhiteSpace(teamId) && !string.IsNullOrWhiteSpace(p8))
            return new ApnsCredentials(keyId, teamId, bundleId, p8, production, FromBundle: false);

        return null;
    }

    public static string SealPayload(string keyId, string teamId, string bundleId, string p8, bool production) =>
        SealPayloadCore(keyId, teamId, bundleId, p8, production, distributable: false);

    /// <summary>Pro CI release balíček — dešifrovatelné na libovolném stroji (s1).</summary>
    public static string SealPayloadDistributable(string keyId, string teamId, string bundleId, string p8, bool production) =>
        SealPayloadCore(keyId, teamId, bundleId, p8, production, distributable: true);

    private static string SealPayloadCore(
        string keyId, string teamId, string bundleId, string p8, bool production, bool distributable)
    {
        var dto = new PayloadDto
        {
            KeyId = keyId.Trim(),
            TeamId = teamId.Trim(),
            BundleId = string.IsNullOrWhiteSpace(bundleId) ? DefaultBundleId : bundleId.Trim(),
            P8 = NormalizePem(p8),
            Production = production
        };
        var json = JsonSerializer.Serialize(dto, JsonOptions);
        return distributable ? SecretBox.SealDistributable(json) : SecretBox.Seal(json);
    }

    private static ApnsCredentials? LoadLocalFile()
    {
        try
        {
            foreach (var path in CandidatePaths())
            {
                if (!File.Exists(path))
                    continue;
                var text = File.ReadAllText(path).Trim();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                string json;
                if (SecretBox.IsSealed(text))
                {
                    if (!SecretBox.TryUnseal(text, out json))
                        continue;
                }
                else if (text.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal)
                         || text.StartsWith("{", StringComparison.Ordinal))
                {
                    // Lokální plaintext jen mimo git — vývoj / ruční nasazení.
                    json = text.StartsWith("{", StringComparison.Ordinal)
                        ? text
                        : JsonSerializer.Serialize(new PayloadDto
                        {
                            KeyId = "",
                            TeamId = "",
                            BundleId = DefaultBundleId,
                            P8 = text,
                            Production = true
                        }, JsonOptions);
                }
                else
                    continue;

                var dto = JsonSerializer.Deserialize<PayloadDto>(json, JsonOptions);
                if (dto is null
                    || string.IsNullOrWhiteSpace(dto.KeyId)
                    || string.IsNullOrWhiteSpace(dto.TeamId)
                    || string.IsNullOrWhiteSpace(dto.P8))
                    continue;

                return new ApnsCredentials(
                    dto.KeyId.Trim(),
                    dto.TeamId.Trim(),
                    string.IsNullOrWhiteSpace(dto.BundleId) ? DefaultBundleId : dto.BundleId.Trim(),
                    NormalizePem(dto.P8),
                    dto.Production,
                    FromBundle: true);
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static IEnumerable<string> CandidatePaths()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "apns.sealed");
        // Starší publish mohl nechat soubor v podadresáři Security/
        yield return Path.Combine(AppContext.BaseDirectory, "Security", "apns.sealed");
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
            yield return Path.Combine(programData, "Tiskarny", "apns.sealed");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
            yield return Path.Combine(local, "Tiskarny", "apns.sealed");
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

    private sealed class PayloadDto
    {
        [JsonPropertyName("keyId")]
        public string KeyId { get; set; } = "";

        [JsonPropertyName("teamId")]
        public string TeamId { get; set; } = "";

        [JsonPropertyName("bundleId")]
        public string BundleId { get; set; } = DefaultBundleId;

        [JsonPropertyName("p8")]
        public string P8 { get; set; } = "";

        [JsonPropertyName("production")]
        public bool Production { get; set; } = true;
    }
}
