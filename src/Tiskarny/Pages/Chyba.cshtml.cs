using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Tiskarny.Pages;

[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class ChybaModel : PageModel
{
    public void OnGet()
    {
    }
}
