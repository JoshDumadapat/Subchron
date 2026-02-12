namespace Subchron.API.Models.Entities;

public class Employee
{
    public int EmpID { get; set; }

    public int OrgID { get; set; }
    public Organization Organization { get; set; } = null!;

    public int? UserID { get; set; }
    public User? User { get; set; }

    public int? DepartmentID { get; set; }

    public string EmpNumber { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string FirstName { get; set; } = null!;
    public string? MiddleName { get; set; }

    public string EmploymentStatus { get; set; } = "Active";
    public string EmploymentType { get; set; } = "Regular";
    public DateTime? DateHired { get; set; }
}
