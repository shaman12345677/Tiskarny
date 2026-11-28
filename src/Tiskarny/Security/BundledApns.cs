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
/// App Store APNs údaje zabalené jako AES schránka (soubor apns.sealed).
/// Plaintext .p8 se do gitu ani do SQLite neukládá.
/// </summary>
public static class BundledApns
{
    public const string DefaultBundleId = "cz.samek.tiskarny";

    private static readonly Lazy<ApnsCredentials?> Cached = new(Load);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static bool IsAvailable => Cached.Value is not null;

    public static ApnsCredentials? TryGet() => Cached.Value;

    /// <summary>
    /// App Store balíček má přednost. Ruční Key/Team/.p8 jen když apns.sealed chybí (vývoj).
    /// </summary>
    public static ApnsCredentials? Resolve(Func<string, string, string> getSetting)
    {
        var bundled = TryGet();
        if (bundled is not null)
            return bundled;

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

    public static string SealPayload(string keyId, string teamId, string bundleId, string p8, bool production)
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
        return SecretBox.Seal(json);
    }

    private static ApnsCredentials? Load()
    {
        try
        {
            var sealedText = ReadSealedResource();
            if (string.IsNullOrWhiteSpace(sealedText))
                return null;
            if (!SecretBox.TryUnseal(sealedText.Trim(), out var json))
                return null;
            var dto = JsonSerializer.Deserialize<PayloadDto>(json, JsonOptions);
            if (dto is null
                || string.IsNullOrWhiteSpace(dto.KeyId)
                || string.IsNullOrWhiteSpace(dto.TeamId)
                || string.IsNullOrWhiteSpace(dto.P8))
                return null;

            return new ApnsCredentials(
                dto.KeyId.Trim(),
                dto.TeamId.Trim(),
                string.IsNullOrWhiteSpace(dto.BundleId) ? DefaultBundleId : dto.BundleId.Trim(),
                NormalizePem(dto.P8),
                dto.Production,
                FromBundle: true);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadSealedResource()
    {
        var asm = typeof(BundledApns).Assembly;
        const string name = "Tiskarny.Security.apns.sealed";
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null)
        {
            // Fallback: soubor vedle EXE (release bez recompile).
            var beside = Path.Combine(AppContext.BaseDirectory, "apns.sealed");
            return File.Exists(beside) ? File.ReadAllText(beside) : null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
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
