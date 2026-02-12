namespace Subchron.API.Models.Auth;

public class SignupResponse
{
    public bool Ok { get; set; }
    public string? Message { get; set; }

    public int OrgId { get; set; }
    public int UserId { get; set; }
    public string Role { get; set; } = "OrgAdmin";
}
