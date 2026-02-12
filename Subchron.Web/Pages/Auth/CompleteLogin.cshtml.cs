using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Subchron.Web.Pages.Auth;

[IgnoreAntiforgeryToken]
public class CompleteLoginModel : PageModel
{
    public record CompleteLoginRequest(int userId, int? orgId, string role);

    public async Task<IActionResult> OnPostAsync([FromBody] CompleteLoginRequest req)
    {
        // basic validation
        if (req.userId <= 0 || string.IsNullOrWhiteSpace(req.role))
            return BadRequest(new { ok = false });

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, req.userId.ToString()),
            new Claim(ClaimTypes.Role, req.role),
            new Claim("role", req.role)
        };

        if (req.orgId.HasValue)
            claims.Add(new Claim("orgId", req.orgId.Value.ToString()));

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);

        return new JsonResult(new { ok = true });
    }
}