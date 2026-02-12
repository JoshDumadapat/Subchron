namespace Subchron.API.Models.Entities;

public class User
{
    public int UserID { get; set; }

    public int? OrgID { get; set; }                 // NULL for SuperAdmin
    public Organization? Organization { get; set; }

    public string Name { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string Password { get; set; } = null!;   // store bcrypt hash

    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }

    // 2FA
    public bool TotpEnabled { get; set; } = false;
    public byte[]? TotpSecret { get; set; }       
    public string? RecoveryCodesHash { get; set; }

    public string? ExternalProvider { get; set; }
    public string? ExternalId { get; set; }
    public bool EmailVerified { get; set; } = false;


    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<PasswordResetToken> PasswordResetTokens { get; set; } = new List<PasswordResetToken>();
    public ICollection<AuthLoginSession> AuthLoginSessions { get; set; } = new List<AuthLoginSession>();
}
