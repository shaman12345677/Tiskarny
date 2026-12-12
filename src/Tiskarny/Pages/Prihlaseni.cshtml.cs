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
public sealed class PrihlaseniModel(SettingsStore settings, LoginRateLimiter rateLimiter) : PageModel
{
    [BindProperty]
    public string Password { get; set; } = "";

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToPage("/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        if (rateLimiter.IsBlocked(HttpContext))
        {
            ModelState.AddModelError(string.Empty, "Příliš mnoho pokusů. Zkuste to za 15 minut.");
            return Page();
        }

        if (!Passwords.Verify(Password, settings.Get(SettingKeys.Password)))
        {
            rateLimiter.RegisterFailure(HttpContext);
            ModelState.AddModelError(string.Empty, "Nesprávné heslo.");
            return Page();
        }

        rateLimiter.RegisterSuccess(HttpContext);
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "spravce")],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return RedirectToPage("/Index");
    }
}
