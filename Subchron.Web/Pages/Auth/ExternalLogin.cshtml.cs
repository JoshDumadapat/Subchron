using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Subchron.Web.Pages.Auth;

public class ExternalLoginModel : PageModel
{
    public IActionResult OnGet(string provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
            return RedirectToPage("/Auth/Login");

        var redirectUrl = Url.Page("/Auth/ExternalLoginCallback");
        var props = new AuthenticationProperties { RedirectUri = redirectUrl };
        return Challenge(props, provider);
    }
}
