using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Subchron.Web.Pages.Auth;

public class ExternalLoginCallbackModel : PageModel
{
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;

    public ExternalLoginCallbackModel(IHttpClientFactory http, IConfiguration config)
    {
        _http = http;
        _config = config;
    }

    public record ExternalLoginResponse(bool Ok, bool RequiresSignup, int UserId, int? OrgId, string? Role, string? Email, string? Name, string? Message);

    public async Task<IActionResult> OnGet()
    {
        var email = User.FindFirst(ClaimTypes.Email)?.Value ?? "";
        var name = User.FindFirst(ClaimTypes.Name)?.Value ?? email;
        var externalId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "";

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(externalId))
            return RedirectToPage("/Auth/Login");

        var client = _http.CreateClient("Subchron.API");

        var resp = await client.PostAsJsonAsync("/api/auth/external-login", new
        {
            provider = "Google",
            externalId,
            email,
            name
        });

        var data = await resp.Content.ReadFromJsonAsync<ExternalLoginResponse>();

        if (data is null)
            return RedirectToPage("/Auth/Login");

        if (data.Ok)
        {
            var loginRes = await HttpContext.RequestServices
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient()
                .PostAsJsonAsync("/Auth/CompleteLogin", new { userId = data.UserId, orgId = data.OrgId, role = data.Role });

            var ok = await loginRes.Content.ReadFromJsonAsync<dynamic>();
            if (ok?.ok == true)
            {
                var dest = data.Role switch
                {
                    "SuperAdmin" => "/SuperAdmin/Dashboard",
                    "Employee" => "/Employee/Dashboard",
                    "OrgAdmin" => "/App/Dashboard",
                    "HR" => "/App/Dashboard",
                    "Manager" => "/App/Dashboard",
                    _ => "/App/Dashboard"
                };

                return Redirect(dest);
            }
        }

        if (data.RequiresSignup)
        {
            var url =
                $"/Landing/SignupDetails?provider=google&email={Uri.EscapeDataString(data.Email ?? email)}" +
                $"&externalId={Uri.EscapeDataString(externalId)}&name={Uri.EscapeDataString(data.Name ?? name)}";

            return Redirect(url);
        }

        return RedirectToPage("/Auth/Login");
    }
}
