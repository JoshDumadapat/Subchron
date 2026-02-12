namespace Subchron.API.Models.Auth;

public class ExternalLoginResponse
{
    public bool Ok { get; set; }
    public string? Message { get; set; }
    public bool RequiresSignup { get; set; }
    public int UserId { get; set; }
    public int? OrgId { get; set; }
    public string? Role { get; set; }
    public string? Email { get; set; }
    public string? Name { get; set; }
}
