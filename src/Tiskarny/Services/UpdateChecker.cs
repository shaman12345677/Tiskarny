using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Tiskarny.Data;

namespace Tiskarny.Services;

public sealed class UpdateChecker(IServiceScopeFactory scopes, ILogger<UpdateChecker> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    private static readonly HttpClient Http = CreateClient();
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

        var token = settings.Get(SettingKeys.UpdateToken);
        var repo = settings.Get(SettingKeys.UpdateRepo, "shaman12345677/Tiskarny").Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            logger.LogWarning("Aktualizace přeskočena: v Nastavení chybí GitHub token.");
            return (false, "V Nastavení chybí GitHub token.");
        }

        if (string.IsNullOrWhiteSpace(repo) || !repo.Contains('/'))
        {
            logger.LogWarning("Aktualizace přeskočena: neplatné GitHub repo ({Repo}).", repo);
            return (false, "Neplatné GitHub repo. Zadejte vlastník/název.");
        }

        var current = CurrentVersion();
        logger.LogInformation("Kontrola aktualizací pro {Repo}, nainstalováno {Current}.", repo, current);
        var (release, fetchError) = await FetchLatestAsync(repo, token, ct);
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

        logger.LogInformation("Stahuji aktualizaci {Tag} ({Current} -> {Latest}).", release.Tag, current, release.Version);
        var work = Path.Combine(Path.GetTempPath(), "Tiskarny-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var zipPath = Path.Combine(work, release.AssetName);
        var extractPath = Path.Combine(work, "content");

        await DownloadAsync(release.AssetUrl, token, zipPath, ct);
        ZipFile.ExtractToDirectory(zipPath, extractPath, overwriteFiles: true);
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

        var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Zdroj \"{source}\" -Cil \"{installDir}\"";
        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = args,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = true,
            WorkingDirectory = installDir
        };
        Process.Start(start);
        logger.LogInformation("Spuštěna aktualizace na {Version}. Služba se brzy restartuje.", release.Version);
        return (true, $"Stahuje se {release.Tag}. Služba se za chvíli restartuje — obnovte stránku.");
    }

    private static async Task<(ReleaseInfo? Release, string? Error)> FetchLatestAsync(string repo, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            return (null, "GitHub token je neplatný nebo vypršel. Vytvořte nový PAT a uložte ho v Nastavení.");
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            return (null, "GitHub token nemá právo číst release. U fine-grained PAT nastavte Contents: Read u tohoto repa.");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (null, "GitHub vrátil 404 — token nemá přístup k soukromému repu, nebo je špatně zadané repo. Fine-grained PAT: vyberte repo Tiskarny a Contents: Read. Classic PAT: scope „repo“.");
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
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (!name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) &&
                    !name.EndsWith("win-x64.zip", StringComparison.OrdinalIgnoreCase))
                    continue;
                assetName = name;
                assetUrl = asset.GetProperty("url").GetString();
                break;
            }
        }

        return (new ReleaseInfo(tag, version, assetUrl, assetName), null);
    }

    private static async Task DownloadAsync(string apiAssetUrl, string token, string targetPath, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, apiAssetUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/octet-stream");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = File.Create(targetPath);
        await input.CopyToAsync(output, ct);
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

    private sealed record ReleaseInfo(string Tag, Version Version, string? AssetUrl, string? AssetName);
}
