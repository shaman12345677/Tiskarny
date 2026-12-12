using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tiskarny.Data;
using Tiskarny.Services;

namespace Tiskarny.Pages;

[AllowAnonymous]
public sealed class PrvniSpusteniModel(AppDb db, SettingsStore settings, SetupState setup) : PageModel
{
    [BindProperty]
    public string Password { get; set; } = "";

    [BindProperty]
    public string Confirm { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await setup.IsConfiguredAsync(db, ct))
            return RedirectToPage("/Index");
        if (!LocalRequest.IsLoopback(HttpContext))
        {
            ModelState.AddModelError(string.Empty,
                "První nastavení hesla je povoleno jen z tohoto serveru (localhost). Otevřete http://127.0.0.1:port na serveru.");
            return Page();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await setup.IsConfiguredAsync(db, ct))
            return RedirectToPage("/Index");
        if (!LocalRequest.IsLoopback(HttpContext))
        {
            ModelState.AddModelError(string.Empty,
                "První nastavení hesla je povoleno jen z tohoto serveru (localhost).");
            return Page();
        }

        if (Password.Length < 8)
        {
            ModelState.AddModelError(string.Empty, "Heslo musí mít aspoň 8 znaků.");
            return Page();
        }

        if (Password != Confirm)
        {
            ModelState.AddModelError(string.Empty, "Hesla se neshodují.");
            return Page();
        }

        settings.Set(SettingKeys.Password, Passwords.Hash(Password));
        await db.SaveChangesAsync(ct);
        setup.MarkConfigured();
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "spravce")],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
        return RedirectToPage("/Index");
    }
}
