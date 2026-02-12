using Microsoft.EntityFrameworkCore;
using Subchron.API.Models.Entities;

namespace Subchron.API.Data;

public class SubchronDbContext : DbContext
{
    public SubchronDbContext(DbContextOptions<SubchronDbContext> options) : base(options) { }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationSettings> OrganizationSettings => Set<OrganizationSettings>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();

    public DbSet<Employee> Employees => Set<Employee>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<AuthLoginSession> AuthLoginSessions => Set<AuthLoginSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Organizations
        modelBuilder.Entity<Organization>(e =>
        {
            e.ToTable("Organizations");
            e.HasKey(x => x.OrgID);

            e.Property(x => x.OrgName).HasMaxLength(100).IsRequired();
            e.Property(x => x.OrgCode).HasMaxLength(30).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();

            e.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            e.HasIndex(x => x.OrgCode).IsUnique();
        });

        // OrganizationSettings (1:1, PK=FK)
        modelBuilder.Entity<OrganizationSettings>(e =>
        {
            e.ToTable("OrganizationSettings");
            e.HasKey(x => x.OrgID);

            e.Property(x => x.Timezone).HasMaxLength(50).IsRequired();
            e.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            e.Property(x => x.AttendanceMode).HasMaxLength(20).IsRequired();
            e.Property(x => x.RoundRule).HasMaxLength(20).IsRequired();

            e.Property(x => x.OTThresholdHours).HasColumnType("decimal(6,2)");
            e.Property(x => x.OTMaxHoursPerDay).HasColumnType("decimal(6,2)");

            e.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.UpdatedAt).HasDefaultValueSql("SYSUTCDATETIME()");

            e.HasOne(x => x.Organization)
             .WithOne(o => o.Settings)
             .HasForeignKey<OrganizationSettings>(x => x.OrgID)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // Plans
        modelBuilder.Entity<Plan>(e =>
        {
            e.ToTable("Plans");
            e.HasKey(x => x.PlanID);

            e.Property(x => x.PlanName).HasMaxLength(30).IsRequired();
            e.Property(x => x.BasePrice).HasColumnType("decimal(10,2)");
            e.Property(x => x.IsActive).HasDefaultValue(true);

            e.HasIndex(x => x.PlanName).IsUnique();
        });

        // Subscriptions
        modelBuilder.Entity<Subscription>(e =>
        {
            e.ToTable("Subscriptions");
            e.HasKey(x => x.SubscriptionID);

            e.Property(x => x.AttendanceMode).HasMaxLength(20).IsRequired();
            e.Property(x => x.BasePrice).HasColumnType("decimal(10,2)");
            e.Property(x => x.ModePrice).HasColumnType("decimal(10,2)");
            e.Property(x => x.FinalPrice).HasColumnType("decimal(10,2)");
            e.Property(x => x.BillingCycle).HasMaxLength(10).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();

            e.Property(x => x.StartDate).HasDefaultValueSql("CONVERT(date, SYSUTCDATETIME())");

            e.HasOne(x => x.Organization)
             .WithMany(o => o.Subscriptions)
             .HasForeignKey(x => x.OrgID)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.Plan)
             .WithMany(p => p.Subscriptions)
             .HasForeignKey(x => x.PlanID)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // Users
        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.UserID);

            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.Property(x => x.Password).HasMaxLength(255).IsRequired();

            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
            e.Property(x => x.TotpEnabled).HasDefaultValue(false);

            // ✅ IMPORTANT FIX: byte[] -> varbinary
            e.Property(x => x.TotpSecret).HasColumnType("varbinary(64)");

            e.Property(x => x.RecoveryCodesHash).HasColumnType("NVARCHAR(MAX)");

            e.Property(x => x.ExternalProvider).HasMaxLength(20);
            e.Property(x => x.ExternalId).HasMaxLength(128);
            e.Property(x => x.EmailVerified).HasDefaultValue(false);

            e.HasIndex(x => new { x.ExternalProvider, x.ExternalId })
             .IsUnique()
             .HasFilter("[ExternalProvider] IS NOT NULL AND [ExternalId] IS NOT NULL");

            e.HasIndex(x => x.Email).IsUnique();

            e.HasOne(x => x.Organization)
             .WithMany(o => o.Users)
             .HasForeignKey(x => x.OrgID)
             .OnDelete(DeleteBehavior.NoAction);
        });

        // Roles
        modelBuilder.Entity<Role>(e =>
        {
            e.ToTable("Roles");
            e.HasKey(x => x.RoleID);

            e.Property(x => x.RoleName).HasMaxLength(25).IsRequired();
            e.Property(x => x.Description).HasMaxLength(150);

            e.HasIndex(x => x.RoleName).IsUnique();
        });

        // UserRoles
        modelBuilder.Entity<UserRole>(e =>
        {
            e.ToTable("UserRoles");
            e.HasKey(x => x.UserRoleID);

            e.Property(x => x.AssignedAt).HasDefaultValueSql("SYSUTCDATETIME()");

            e.HasOne(x => x.User)
             .WithMany(u => u.UserRoles)
             .HasForeignKey(x => x.UserID)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.Role)
             .WithMany(r => r.UserRoles)
             .HasForeignKey(x => x.RoleID)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.UserID, x.RoleID }).IsUnique();
        });

        // Employees
        modelBuilder.Entity<Employee>(e =>
        {
            e.ToTable("Employees");
            e.HasKey(x => x.EmpID);

            e.Property(x => x.EmpNumber).HasMaxLength(25).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(50).IsRequired();
            e.Property(x => x.FirstName).HasMaxLength(50).IsRequired();
            e.Property(x => x.MiddleName).HasMaxLength(50);

            e.Property(x => x.EmploymentStatus).HasMaxLength(20).IsRequired();
            e.Property(x => x.EmploymentType).HasMaxLength(20).IsRequired();

            e.HasOne(x => x.Organization)
             .WithMany()
             .HasForeignKey(x => x.OrgID)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.User)
             .WithMany()
             .HasForeignKey(x => x.UserID)
             .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => new { x.OrgID, x.EmpNumber }).IsUnique();
        });

        // PasswordResetTokens
        modelBuilder.Entity<PasswordResetToken>(e =>
        {
            e.ToTable("PasswordResetTokens");
            e.HasKey(x => x.TokenID);

            e.Property(x => x.TokenHash).HasMaxLength(255).IsRequired();
            e.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");

            e.HasOne(x => x.User)
             .WithMany(u => u.PasswordResetTokens)
             .HasForeignKey(x => x.UserID)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => x.UserID);
            e.HasIndex(x => x.TokenHash);
        });

        // AuthLoginSessions
        modelBuilder.Entity<AuthLoginSession>(e =>
        {
            e.ToTable("AuthLoginSessions");
            e.HasKey(x => x.SessionID);

            e.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");

            e.HasOne(x => x.User)
             .WithMany(u => u.AuthLoginSessions)
             .HasForeignKey(x => x.UserID)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => x.UserID);
        });

        // Seed Roles
        modelBuilder.Entity<Role>().HasData(
            new Role { RoleID = 1, RoleName = "SuperAdmin", Description = "System owner" },
            new Role { RoleID = 2, RoleName = "OrgAdmin", Description = "Organization admin" },
            new Role { RoleID = 3, RoleName = "HR", Description = "HR manager" },
            new Role { RoleID = 4, RoleName = "Manager", Description = "Approver/manager" },
            new Role { RoleID = 5, RoleName = "Employee", Description = "Standard employee" },
            new Role { RoleID = 6, RoleName = "Payroll", Description = "Payroll/export role" }
        );

        // Seed Plans
        modelBuilder.Entity<Plan>().HasData(
            new Plan { PlanID = 1, PlanName = "Basic", BasePrice = 0m, MaxEmployees = 50, RetentionMonths = 3, IsActive = true },
            new Plan { PlanID = 2, PlanName = "Standard", BasePrice = 0m, MaxEmployees = 200, RetentionMonths = 12, IsActive = true },
            new Plan { PlanID = 3, PlanName = "Enterprise", BasePrice = 0m, MaxEmployees = 999999, RetentionMonths = 24, IsActive = true }
        );

        // SuperAdmin user 
        modelBuilder.Entity<User>().HasData(
            new User
            {
                UserID = 1, 
                OrgID = null,
                Name = "Josh Dumadapat",
                Email = "ivanjoshdumadapat30@gmail.com",
                Password = "$2a$11$Aq6k23IxUxMsGwOMuwWQme7xSDkzu3N47OHmvsB44dQxdVLJLyMBe",
                IsActive = true,
                TotpEnabled = false,
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            }
        );

        // Assign SuperAdmin role
        modelBuilder.Entity<UserRole>().HasData(
            new UserRole
            {
                UserRoleID = 1,
                UserID = 1,
                RoleID = 1, 
                AssignedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            }
        );

    }
}
