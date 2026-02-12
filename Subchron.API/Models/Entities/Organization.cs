namespace Subchron.API.Models.Entities;

public class Organization
{
    public int OrgID { get; set; }
    public string OrgName { get; set; } = null!;
    public string OrgCode { get; set; } = null!;
    public string Status { get; set; } = "Trial";
    public DateTime CreatedAt { get; set; }

    public OrganizationSettings? Settings { get; set; }
    public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();
    public ICollection<User> Users { get; set; } = new List<User>();
}
