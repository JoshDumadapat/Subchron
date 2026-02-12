namespace Subchron.API.Models.Entities;

public class UserRole
{
    public int UserRoleID { get; set; }

    public int UserID { get; set; }
    public User User { get; set; } = null!;

    public int RoleID { get; set; }
    public Role Role { get; set; } = null!;

    public DateTime AssignedAt { get; set; }
}
