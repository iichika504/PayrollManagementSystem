using System.ComponentModel.DataAnnotations;

namespace PayrollManagementSystem.Models;

public enum AppRole
{
    SuperAdmin = 0,
    HrAdmin = 1,
    Supervisor = 2,
    Employee = 3
}

public enum AccountStatus
{
    PendingActivation = 0,
    Active = 1,
    Disabled = 2
}

public enum KeyPurpose
{
    Activation = 0,
    PasswordReset = 1
}

public class UserAccount
{
    public int Id { get; set; }

    [Required, StringLength(50)]
    public string Username { get; set; } = "";

    [Required, StringLength(50)]
    public string UsernameNormalized { get; set; } = "";

    [Required, StringLength(100)]
    public string DisplayName { get; set; } = "";

    public AppRole Role { get; set; } = AppRole.Employee;

    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public string PasswordHash { get; set; } = "";

    public AccountStatus Status { get; set; } = AccountStatus.PendingActivation;

    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEnd { get; set; }

    // Changes whenever the password, role or status changes. Old sessions stop working.
    [StringLength(40)]
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [StringLength(50)]
    public string CreatedBy { get; set; } = "";

    public DateTime? LastLoginAt { get; set; }
    public DateTime? PasswordChangedAt { get; set; }

    // Saved look-and-feel preferences, so they follow the account to any browser.
    public int ThemePreference { get; set; }        // 0 = Light, 1 = Dark, 2 = Auto
    public bool CompactDensity { get; set; }
    public bool ReduceMotion { get; set; }
    public bool SidebarCollapsed { get; set; }

    public List<AccessKey> Keys { get; set; } = new();
    public List<SupervisorDepartment> SupervisedDepartments { get; set; } = new();
}

public class AccessKey
{
    public int Id { get; set; }

    public int UserAccountId { get; set; }
    public UserAccount? UserAccount { get; set; }

    public KeyPurpose Purpose { get; set; }

    // SHA-256 of the key. The key itself is never stored.
    [Required, StringLength(64)]
    public string KeyHash { get; set; } = "";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public int FailedAttempts { get; set; }

    [StringLength(50)]
    public string CreatedBy { get; set; } = "";
}

public class SupervisorDepartment
{
    public int Id { get; set; }

    public int UserAccountId { get; set; }
    public UserAccount? UserAccount { get; set; }

    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
}

public class RolePermission
{
    public int Id { get; set; }
    public AppRole Role { get; set; }

    [Required, StringLength(60)]
    public string Permission { get; set; } = "";

    public bool Granted { get; set; }
}

public class FeatureFlag
{
    public int Id { get; set; }

    [Required, StringLength(40)]
    public string Key { get; set; } = "";

    public bool Enabled { get; set; } = true;
}

public class SecuritySettings
{
    public int Id { get; set; }

    [Range(5, 10080)]
    public int KeyExpiryMinutes { get; set; } = 60;

    [Range(3, 10)]
    public int MaxFailedAttempts { get; set; } = 5;

    [Range(1, 1440)]
    public int LockoutMinutes { get; set; } = 15;

    [Range(8, 64)]
    public int MinPasswordLength { get; set; } = 10;

    [Range(1, 72)]
    public int SessionHours { get; set; } = 8;

    public bool MaintenanceMode { get; set; }

    [StringLength(300)]
    public string MaintenanceMessage { get; set; } = "";

    public bool AutoBackupEnabled { get; set; }

    [Range(0, 23)]
    public int AutoBackupHour { get; set; } = 2;

    [Range(1, 90)]
    public int BackupKeepCount { get; set; } = 14;

    public DateTime? LastAutoBackupAt { get; set; }

    // Lets the app apply one-time upgrades to access defaults.
    public int CatalogVersion { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? AccountId { get; set; }

    [StringLength(50)]
    public string Username { get; set; } = "";

    [StringLength(60)]
    public string Action { get; set; } = "";

    [StringLength(150)]
    public string Target { get; set; } = "";

    [StringLength(500)]
    public string Details { get; set; } = "";

    [StringLength(45)]
    public string IpAddress { get; set; } = "";
}