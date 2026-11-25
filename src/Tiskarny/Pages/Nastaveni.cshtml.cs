using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tiskarny.Data;
using Tiskarny.Models;
using Tiskarny.Services;

namespace Tiskarny.Pages;

public sealed class NastaveniModel(AppDb db, SettingsStore settings, Mailer mailer, AppPaths paths, UpdateChecker updates) : PageModel
{
    public AppPaths Paths { get; } = paths;
    public string AppVersion { get; private set; } = UpdateChecker.CurrentVersionText();
    public bool HasSmtpPassword { get; private set; }
    public bool HasUpdateToken { get; private set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty]
    public PasswordModel Password { get; set; } = new();

    public void OnGet() => Load();

    public async Task<IActionResult> OnPostUlozitAsync(CancellationToken ct)
    {
        if (!TryApply(out var error))
        {
            ModelState.AddModelError(string.Empty, error);
            HasSmtpPassword = !string.IsNullOrEmpty(settings.Get(SettingKeys.SmtpPassword));
            HasUpdateToken = !string.IsNullOrEmpty(settings.Get(SettingKeys.UpdateToken));
            return Page();
        }

        await db.SaveChangesAsync(ct);
        TempData["Ok"] = "Nastavení je uložené.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostZkusitEmailAsync(CancellationToken ct)
    {
        if (!TryApply(out var error))
        {
            ModelState.AddModelError(string.Empty, error);
            HasSmtpPassword = !string.IsNullOrEmpty(settings.Get(SettingKeys.SmtpPassword));
            HasUpdateToken = !string.IsNullOrEmpty(settings.Get(SettingKeys.UpdateToken));
            return Page();
        }

        await db.SaveChangesAsync(ct);
        var sample = new RaisedAlert(Guid.Empty, "Zkušební tiskárna", "warning", "Tohle je zkušební zpráva ze sledování tiskáren.", MailPolicy.CategoryWarning);
        var result = await mailer.SendAsync([sample], settings, ct, ignoreSendWindow: true);
        if (result.Ok)
            TempData["Ok"] = result.Detail;
        else
            TempData["Chyba"] = result.Detail;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostZkontrolovatAktualizaciAsync(CancellationToken ct)
    {
        if (!TryApply(out var error))
        {
            ModelState.AddModelError(string.Empty, error);
            HasSmtpPassword = !string.IsNullOrEmpty(settings.Get(SettingKeys.SmtpPassword));
            HasUpdateToken = !string.IsNullOrEmpty(settings.Get(SettingKeys.UpdateToken));
            return Page();
        }

        await db.SaveChangesAsync(ct);
        var result = await updates.CheckNowAsync(manual: true, ct);
        if (result.Ok)
            TempData["Ok"] = result.Detail;
        else
            TempData["Chyba"] = result.Detail;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostHesloAsync(CancellationToken ct)
    {
        ModelState.Clear();
        Load();
        var stored = settings.Get(SettingKeys.Password);
        if (!Passwords.Verify(Password.Current ?? "", stored))
        {
            ModelState.AddModelError(string.Empty, "Současné heslo nesedí.");
            return Page();
        }

        if ((Password.Next ?? "").Length < 8)
        {
            ModelState.AddModelError(string.Empty, "Nové heslo musí mít aspoň 8 znaků.");
            return Page();
        }

        if (Password.Next != Password.Confirm || Password.Next is null)
        {
            ModelState.AddModelError(string.Empty, "Nová hesla se neshodují.");
            return Page();
        }

        settings.Set(SettingKeys.Password, Passwords.Hash(Password.Next!));
        await db.SaveChangesAsync(ct);
        TempData["Ok"] = "Heslo je změněné.";
        return RedirectToPage();
    }

    private void Load()
    {
        AppVersion = UpdateChecker.CurrentVersionText();
        HasSmtpPassword = !string.IsNullOrEmpty(settings.Get(SettingKeys.SmtpPassword));
        HasUpdateToken = !string.IsNullOrEmpty(settings.Get(SettingKeys.UpdateToken));
        Input = new InputModel
        {
            IntervalSeconds = settings.GetInt(SettingKeys.Interval, 60),
            WarningPercent = settings.GetInt(SettingKeys.Warning, 15),
            CriticalPercent = settings.GetInt(SettingKeys.Critical, 5),
            PublicUrl = settings.Get(SettingKeys.PublicUrl, "http://localhost:5080"),
            SmtpHost = settings.Get(SettingKeys.SmtpHost),
            SmtpPort = settings.GetInt(SettingKeys.SmtpPort, 587),
            SmtpUser = settings.Get(SettingKeys.SmtpUser),
            SmtpPassword = HasSmtpPassword ? MailPolicy.SecretMask : "",
            SmtpFrom = settings.Get(SettingKeys.SmtpFrom),
            SmtpTo = settings.Get(SettingKeys.SmtpTo),
            SmtpSecurity = settings.Get(SettingKeys.SmtpSecurity, "auto"),
            MailOffline = settings.Get(SettingKeys.MailOffline, "1") == "1",
            MailToner = settings.Get(SettingKeys.MailToner, "1") == "1",
            MailPaper = settings.Get(SettingKeys.MailPaper, "1") == "1",
            MailJam = settings.Get(SettingKeys.MailJam, "1") == "1",
            MailService = settings.Get(SettingKeys.MailService, "1") == "1",
            MailWarning = settings.Get(SettingKeys.MailWarning, "1") == "1",
            MailWindowEnabled = settings.Get(SettingKeys.MailWindowEnabled, "0") == "1",
            MailWindowStart = settings.Get(SettingKeys.MailWindowStart, "06:00"),
            MailWindowEnd = settings.Get(SettingKeys.MailWindowEnd, "22:00"),
            UpdateEnabled = settings.Get(SettingKeys.UpdateEnabled, "1") == "1",
            UpdateRepo = settings.Get(SettingKeys.UpdateRepo, "shaman12345677/Tiskarny"),
            UpdateToken = HasUpdateToken ? MailPolicy.SecretMask : ""
        };
    }

    private bool TryApply(out string error)
    {
        error = "";
        if (!ModelState.IsValid)
        {
            error = "Zkontrolujte vyplněné hodnoty.";
            return false;
        }

        if (Input.CriticalPercent >= Input.WarningPercent)
        {
            error = "Kritická mez musí být nižší než varování.";
            return false;
        }

        var repo = (Input.UpdateRepo ?? "").Trim().Trim('/');
        if (repo.Length > 0 && !repo.Contains('/'))
        {
            error = "GitHub repo zadejte jako vlastník/název, například shaman12345677/Tiskarny.";
            return false;
        }

        if (Input.MailWindowEnabled)
        {
            if (!MailPolicy.TryParseTime(Input.MailWindowStart, out _) || !MailPolicy.TryParseTime(Input.MailWindowEnd, out _))
            {
                error = "Čas odesílání zadejte jako HH:MM, například 06:00.";
                return false;
            }
        }

        var url = (Input.PublicUrl ?? "").Trim();
        if (url.Length > 0 && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "http://" + url;

        settings.Set(SettingKeys.Interval, Input.IntervalSeconds.ToString());
        settings.Set(SettingKeys.Warning, Input.WarningPercent.ToString());
        settings.Set(SettingKeys.Critical, Input.CriticalPercent.ToString());
        settings.Set(SettingKeys.PublicUrl, url);
        settings.Set(SettingKeys.SmtpHost, (Input.SmtpHost ?? "").Trim());
        settings.Set(SettingKeys.SmtpPort, Input.SmtpPort.ToString());
        settings.Set(SettingKeys.SmtpUser, (Input.SmtpUser ?? "").Trim());
        settings.Set(SettingKeys.SmtpFrom, (Input.SmtpFrom ?? "").Trim());
        settings.Set(SettingKeys.SmtpTo, (Input.SmtpTo ?? "").Trim());
        settings.Set(SettingKeys.SmtpSecurity, Input.SmtpSecurity);
        if (!MailPolicy.IsSecretMask(Input.SmtpPassword))
            settings.Set(SettingKeys.SmtpPassword, Input.SmtpPassword!);
        settings.Set(SettingKeys.MailOffline, Input.MailOffline ? "1" : "0");
        settings.Set(SettingKeys.MailToner, Input.MailToner ? "1" : "0");
        settings.Set(SettingKeys.MailPaper, Input.MailPaper ? "1" : "0");
        settings.Set(SettingKeys.MailJam, Input.MailJam ? "1" : "0");
        settings.Set(SettingKeys.MailService, Input.MailService ? "1" : "0");
        settings.Set(SettingKeys.MailWarning, Input.MailWarning ? "1" : "0");
        settings.Set(SettingKeys.MailWindowEnabled, Input.MailWindowEnabled ? "1" : "0");
        settings.Set(SettingKeys.MailWindowStart, string.IsNullOrWhiteSpace(Input.MailWindowStart) ? "06:00" : Input.MailWindowStart.Trim());
        settings.Set(SettingKeys.MailWindowEnd, string.IsNullOrWhiteSpace(Input.MailWindowEnd) ? "22:00" : Input.MailWindowEnd.Trim());
        settings.Set(SettingKeys.UpdateEnabled, Input.UpdateEnabled ? "1" : "0");
        settings.Set(SettingKeys.UpdateRepo, string.IsNullOrWhiteSpace(repo) ? "shaman12345677/Tiskarny" : repo);
        if (!MailPolicy.IsSecretMask(Input.UpdateToken))
            settings.Set(SettingKeys.UpdateToken, Input.UpdateToken!.Trim());
        return true;
    }

    public sealed class InputModel
    {
        [Range(15, 3600)]
        public int IntervalSeconds { get; set; } = 60;

        [Range(2, 50)]
        public int WarningPercent { get; set; } = 15;

        [Range(1, 49)]
        public int CriticalPercent { get; set; } = 5;

        [MaxLength(300)]
        public string? PublicUrl { get; set; }

        [MaxLength(200)]
        public string? SmtpHost { get; set; }

        [Range(1, 65535)]
        public int SmtpPort { get; set; } = 587;

        [MaxLength(200)]
        public string? SmtpUser { get; set; }

        [MaxLength(400)]
        public string? SmtpPassword { get; set; }

        [MaxLength(200)]
        public string? SmtpFrom { get; set; }

        [MaxLength(500)]
        public string? SmtpTo { get; set; }

        public string SmtpSecurity { get; set; } = "auto";

        public bool MailOffline { get; set; } = true;
        public bool MailToner { get; set; } = true;
        public bool MailPaper { get; set; } = true;
        public bool MailJam { get; set; } = true;
        public bool MailService { get; set; } = true;
        public bool MailWarning { get; set; } = true;
        public bool MailWindowEnabled { get; set; }

        [MaxLength(8)]
        public string? MailWindowStart { get; set; } = "06:00";

        [MaxLength(8)]
        public string? MailWindowEnd { get; set; } = "22:00";

        public bool UpdateEnabled { get; set; } = true;

        [MaxLength(200)]
        public string? UpdateRepo { get; set; }

        [MaxLength(400)]
        public string? UpdateToken { get; set; }
    }

    public sealed class PasswordModel
    {
        public string? Current { get; set; }
        public string? Next { get; set; }
        public string? Confirm { get; set; }
    }
}
