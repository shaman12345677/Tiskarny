using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tiskarny.Data;

namespace Tiskarny.Services;

public sealed class UpdateChecker(IServiceScopeFactory scopes, ILogger<UpdateChecker> logger) : BackgroundService
{
    public const string DefaultRepo = "shaman12345677/Tiskarny";

    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    private static readonly HttpClient Http = CreateClient();

    private static readonly HashSet<string> AllowedDownloadHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "www.github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    };

    private readonly SemaphoreSlim gate = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckNowAsync(manual: false, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Kontrola aktualizace selhala.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async Task<(bool Ok, string Detail)> CheckNowAsync(bool manual, CancellationToken ct)
    {
        if (!await gate.WaitAsync(0, ct))
            return (false, "Kontrola aktualizace už běží.");

        try
        {
            return await CheckCoreAsync(manual, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Kontrola aktualizace selhala.");
            return (false, "Kontrola selhala: " + ex.Message);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<(bool Ok, string Detail)> CheckCoreAsync(bool manual, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsStore>();
        if (!manual && settings.Get(SettingKeys.UpdateEnabled, "1") != "1")
        {
            logger.LogInformation("Automatické aktualizace jsou vypnuté.");
            return (true, "Automatické aktualizace jsou vypnuté.");
        }

        var repo = DefaultRepo;
        var current = CurrentVersion();
        logger.LogInformation("Kontrola aktualizací pro {Repo}, nainstalováno {Current}.", repo, current);
        var (release, fetchError) = await FetchLatestAsync(repo, ct);
        if (release is null)
        {
            logger.LogWarning("Nepodařilo se načíst nejnovější release z {Repo}: {Error}", repo, fetchError);
            return (false, fetchError ?? "Nepodařilo se načíst release z GitHubu.");
        }

        if (release.Version <= current)
        {
            logger.LogInformation("Aktuální verze {Current}, nejnovější {Latest} — nic ke stažení.", current, release.Version);
            return (true, $"Máte aktuální verzi {CurrentVersionText()} (nejnovější na GitHubu: {release.Version.Major}.{release.Version.Minor}.{release.Version.Build}).");
        }

        if (string.IsNullOrWhiteSpace(release.AssetUrl) || string.IsNullOrWhiteSpace(release.AssetName))
        {
            logger.LogWarning("Release {Tag} nemá zip balíček.", release.Tag);
            return (false, $"Release {release.Tag} nemá zip balíček.");
        }

        if (string.IsNullOrWhiteSpace(release.Sha256Url) && string.IsNullOrWhiteSpace(release.Sha256Inline))
        {
            logger.LogWarning("Release {Tag} nemá SHA-256 (ani asset digest) — aktualizace odmítnuta.", release.Tag);
            return (false, $"Release {release.Tag} nemá SHA-256. Aktualizace byla z bezpečnostních důvodů odmítnuta.");
        }

        if (!IsAllowedDownloadUrl(release.AssetUrl))
        {
            logger.LogWarning("URL balíčku není na allowlistu: {Url}", release.AssetUrl);
            return (false, "URL balíčku není důvěryhodná (mimo GitHub).");
        }

        logger.LogInformation("Stahuji aktualizaci {Tag} ({Current} -> {Latest}).", release.Tag, current, release.Version);
        var work = Path.Combine(Path.GetTempPath(), "Tiskarny-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var zipPath = Path.Combine(work, Path.GetFileName(release.AssetName));
        var extractPath = Path.Combine(work, "content");

        await DownloadAsync(release.AssetUrl, zipPath, ct);

        // Preferuj samostatný *.sha256 z Releases; jinak GitHub API field digest.
        string? expectedHash = null;
        if (!string.IsNullOrWhiteSpace(release.Sha256Url))
        {
            if (!IsAllowedDownloadUrl(release.Sha256Url))
                return (false, "URL kontrolního součtu není důvěryhodná.");
            var hashPath = Path.Combine(work, Path.GetFileName(release.AssetName) + ".sha256");
            await DownloadAsync(release.Sha256Url, hashPath, ct);
            expectedHash = ParseSha256File(await File.ReadAllTextAsync(hashPath, ct), release.AssetName);
        }
        else
            expectedHash = release.Sha256Inline;

        if (string.IsNullOrWhiteSpace(expectedHash))
            return (false, "Nepodařilo se načíst očekávaný SHA-256.");

        var actualHash = await ComputeSha256HexAsync(zipPath, ct);
        var expectedNorm = expectedHash.Trim().ToLowerInvariant();
        var actualNorm = actualHash.ToLowerInvariant();
        if (expectedNorm.Length != actualNorm.Length
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualNorm),
                Encoding.ASCII.GetBytes(expectedNorm)))
        {
            logger.LogError("SHA-256 nesedí pro {Tag}: očekáváno {Expected}, spočteno {Actual}.", release.Tag, expectedHash, actualHash);
            return (false, "Kontrolní součet SHA-256 nesedí — aktualizace zrušena.");
        }

        SafeExtractZip(zipPath, extractPath);
        var source = FindAppRoot(extractPath);
        if (source is null)
        {
            logger.LogWarning("V archivu chybí Tiskarny.exe.");
            return (false, "V archivu chybí Tiskarny.exe.");
        }

        var installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var script = Path.Combine(installDir, "aktualizace.ps1");
        if (!File.Exists(script))
            script = Path.Combine(source, "aktualizace.ps1");
        if (!File.Exists(script))
        {
            logger.LogWarning("Chybí aktualizace.ps1.");
            return (false, "Chybí aktualizace.ps1.");
        }

        if (!OperatingSystem.IsWindows())
            return (false, $"Je dostupná verze {release.Tag}, ale aktualizace běží jen na Windows Serveru.");

        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = true,
            WorkingDirectory = installDir
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(script);
        start.ArgumentList.Add("-Zdroj");
        start.ArgumentList.Add(source);
        start.ArgumentList.Add("-Cil");
        start.ArgumentList.Add(installDir);
        Process.Start(start);
        logger.LogInformation("Spuštěna aktualizace na {Version}. Služba se brzy restartuje.", release.Version);
        return (true, $"Stahuje se {release.Tag}. Služba se za chvíli restartuje — obnovte stránku.");
    }

    private static async Task<(ReleaseInfo? Release, string? Error)> FetchLatestAsync(string repo, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (null, "GitHub vrátil 404 — repo nebo release neexistuje, případně ještě není veřejné.");
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            return (null, "GitHub API odmítlo požadavek (limit / Forbidden). Zkuste to později.");
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            return (null, "GitHub API vrátilo 401 — pro veřejné Releases token není potřeba; zkontrolujte síť/proxy.");
        if (!response.IsSuccessStatusCode)
            return (null, $"GitHub API odpovědělo {(int)response.StatusCode} {response.ReasonPhrase}.");

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var version = ParseVersion(tag);
        if (version is null)
            return (null, $"Release má neplatný tag ({tag}).");

        string? assetUrl = null;
        string? assetName = null;
        string? sha256Url = null;
        string? sha256Inline = null;
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                var url = asset.TryGetProperty("browser_download_url", out var browser)
                    ? browser.GetString()
                    : asset.GetProperty("url").GetString();

                if (name.EndsWith("-win-x64.zip.sha256", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith("win-x64.zip.sha256", StringComparison.OrdinalIgnoreCase))
                {
                    sha256Url = url;
                    continue;
                }

                if (!name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith("win-x64.zip", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                    continue;
                assetName = name;
                assetUrl = url;
                // GitHub API už u assetů vrací digest (sha256:…); použijeme jako fallback
                // když release ještě nemá samostatný *.sha256 soubor.
                if (asset.TryGetProperty("digest", out var digestEl))
                    sha256Inline = ParseDigestField(digestEl.GetString());
            }
        }

        return (new ReleaseInfo(tag, version, assetUrl, assetName, sha256Url, sha256Inline), null);
    }

    /// <summary>Parsuje GitHub asset <c>digest</c> ve tvaru <c>sha256:hex</c>.</summary>
    public static string? ParseDigestField(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
            return null;
        var value = digest.Trim();
        const string prefix = "sha256:";
        if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            value = value[prefix.Length..].Trim();
        return IsHexSha256(value) ? value.ToLowerInvariant() : null;
    }

    private static async Task DownloadAsync(string assetUrl, string targetPath, CancellationToken ct)
    {
        if (!IsAllowedDownloadUrl(assetUrl))
            throw new InvalidOperationException("URL ke stažení není na allowlistu: " + assetUrl);

        using var request = new HttpRequestMessage(HttpMethod.Get, assetUrl);
        if (assetUrl.Contains("api.github.com", StringComparison.OrdinalIgnoreCase))
            request.Headers.Accept.ParseAdd("application/octet-stream");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        // Po redirectu znovu zkontrolovat finální hostitele.
        var finalUri = response.RequestMessage?.RequestUri ?? new Uri(assetUrl);
        if (!IsAllowedDownloadHost(finalUri.Host) || finalUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Finální URL po přesměrování není důvěryhodná: " + finalUri);

        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(targetPath);
        await input.CopyToAsync(output, ct);
    }

    public static bool IsAllowedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps)
            return false;
        return IsAllowedDownloadHost(uri.Host);
    }

    private static bool IsAllowedDownloadHost(string host)
    {
        if (AllowedDownloadHosts.Contains(host))
            return true;
        // Poddomény githubusercontent.com
        return host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    public static string ParseSha256File(string content, string assetName)
    {
        foreach (var raw in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && IsHexSha256(parts[0]))
                return parts[0].ToLowerInvariant();
            if (parts.Length >= 2 && IsHexSha256(parts[0]))
            {
                var name = parts[1].TrimStart('*');
                if (name.Equals(assetName, StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(assetName, StringComparison.OrdinalIgnoreCase)
                    || parts.Length == 2)
                    return parts[0].ToLowerInvariant();
            }
        }

        throw new InvalidOperationException("Soubor .sha256 neobsahuje platný kontrolní součet.");
    }

    private static bool IsHexSha256(string value) =>
        value.Length == 64 && value.All(static c => Uri.IsHexDigit(c));

    private static async Task<string> ComputeSha256HexAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static void SafeExtractZip(string zipPath, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        var destFull = Path.GetFullPath(destinationDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
            {
                var dirTarget = Path.GetFullPath(Path.Combine(destinationDirectory, entry.FullName));
                if (!dirTarget.StartsWith(destFull, StringComparison.OrdinalIgnoreCase)
                    && !dirTarget.Equals(destFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("ZIP obsahuje nebezpečnou cestu: " + entry.FullName);
                Directory.CreateDirectory(dirTarget);
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(destinationDirectory, entry.FullName));
            if (!target.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("ZIP obsahuje nebezpečnou cestu: " + entry.FullName);

            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static string? FindAppRoot(string extractPath)
    {
        if (File.Exists(Path.Combine(extractPath, "Tiskarny.exe")))
            return extractPath;
        foreach (var dir in Directory.EnumerateDirectories(extractPath))
        {
            if (File.Exists(Path.Combine(dir, "Tiskarny.exe")))
                return dir;
        }

        return null;
    }

    public static Version CurrentVersion()
    {
        var informational = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var clean = informational.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            if (Version.TryParse(clean, out var fromInfo))
                return fromInfo;
        }

        return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
    }

    public static string CurrentVersionText()
    {
        var v = CurrentVersion();
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }

    private static Version? ParseVersion(string tag)
    {
        var text = tag.Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            text = text[1..];
        return Version.TryParse(text, out var version) ? version : null;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tiskarny-Updater");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    private sealed record ReleaseInfo(
        string Tag,
        Version Version,
        string? AssetUrl,
        string? AssetName,
        string? Sha256Url,
        string? Sha256Inline);
}
