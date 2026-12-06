using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

// ===== Security settings =====

public interface ISecuritySettingsService
{
    Task<SecuritySettings> GetAsync();
    Task<string?> SaveAsync(SecuritySettings settings);
}

public sealed class SecuritySettingsService : ISecuritySettingsService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public SecuritySettingsService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
    }

    public async Task<SecuritySettings> GetAsync()
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemSecurity))
            throw new UnauthorizedAccessException("You do not have permission to view security settings.");

        await using var db = await _factory.CreateDbContextAsync();
        return await db.SecuritySettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync() ?? new SecuritySettings();
    }

    public async Task<string?> SaveAsync(SecuritySettings settings)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemSecurity))
            return "You do not have permission to change security settings.";

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings? existing = await db.SecuritySettings.OrderBy(s => s.Id).FirstOrDefaultAsync();

        if (existing is null)
        {
            existing = new SecuritySettings();
            db.SecuritySettings.Add(existing);
        }

        existing.KeyExpiryMinutes = Math.Clamp(settings.KeyExpiryMinutes, 5, 10080);
        existing.MaxFailedAttempts = Math.Clamp(settings.MaxFailedAttempts, 3, 10);
        existing.LockoutMinutes = Math.Clamp(settings.LockoutMinutes, 1, 1440);
        existing.MinPasswordLength = Math.Clamp(settings.MinPasswordLength, 8, 64);
        existing.SessionHours = Math.Clamp(settings.SessionHours, 1, 72);

        await db.SaveChangesAsync();
        await _audit.LogAsync("security.settings.changed");
        return null;
    }
}

// ===== Permission matrix changes (checked and logged) =====

public interface IAccessAdminService
{
    Task<string?> SetGrantAsync(AppRole role, string permission, bool granted);
    Task<string?> SetFeatureAsync(string feature, bool enabled);
    Task<string?> ResetDefaultsAsync();
}

public sealed class AccessAdminService : IAccessAdminService
{
    private readonly IPermissionService _permissions;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public AccessAdminService(IPermissionService permissions, UserSession session, IAuditService audit)
    {
        _permissions = permissions;
        _session = session;
        _audit = audit;
    }

    private async Task<string?> CheckAsync()
    {
        await _session.EnsureAsync();
        return _session.Can(Permissions.SystemAccess) ? null : "You do not have permission to change access control.";
    }

    public async Task<string?> SetGrantAsync(AppRole role, string permission, bool granted)
    {
        string? denied = await CheckAsync();
        if (denied is not null)
            return denied;

        // Only the Super Administrator decides who holds the administrative permissions.
        if (permission.StartsWith("system.", StringComparison.Ordinal) && !_session.IsSuperAdmin)
            return "Only the Super Administrator can change administrative permissions.";

        await _permissions.SetGrantAsync(role, permission, granted);
        await _audit.LogAsync("access.permission", RoleInfo.Name(role), $"{permission} = {(granted ? "granted" : "revoked")}");
        return null;
    }

    public async Task<string?> SetFeatureAsync(string feature, bool enabled)
    {
        string? denied = await CheckAsync();
        if (denied is not null)
            return denied;

        await _permissions.SetFeatureAsync(feature, enabled);
        await _audit.LogAsync("access.feature", feature, enabled ? "turned on" : "turned off");
        return null;
    }

    public async Task<string?> ResetDefaultsAsync()
    {
        string? denied = await CheckAsync();
        if (denied is not null)
            return denied;

        if (!_session.IsSuperAdmin)
            return "Only the Super Administrator can reset access to the defaults.";

        await _permissions.ResetDefaultsAsync();
        await _audit.LogAsync("access.reset", "all", "Permissions and feature switches reset to defaults.");
        return null;
    }
}

// ===== Backups =====

public sealed record BackupFile(string Name, long SizeBytes, DateTime CreatedAt);

public interface IBackupService
{
    Task<string?> CreateAsync();
    List<BackupFile> List();
    Task<string?> DeleteAsync(string name);
}

public sealed class BackupService : IBackupService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;
    private readonly IWebHostEnvironment _env;

    public BackupService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit, IWebHostEnvironment env)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
        _env = env;
    }

    public static string GetFolder(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "Backups");

    public static bool IsValidName(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"^payroll-(auto-|pre-)?\d{8}-\d{6}\.db$");

    public async Task<string?> CreateAsync()
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemDatabase))
            return "You do not have permission to create backups.";

        try
        {
            string folder = GetFolder(_env);
            Directory.CreateDirectory(folder);

            string name = $"payroll-{DateTime.Now:yyyyMMdd-HHmmss}.db";
            string path = Path.Combine(folder, name);

            await using var db = await _factory.CreateDbContextAsync();
            await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{path.Replace("'", "''")}'");

            await _audit.LogAsync("backup.created", name);
            return null;
        }
        catch (Exception ex)
        {
            return $"The backup could not be created: {ex.Message}";
        }
    }

    public List<BackupFile> List()
    {
        string folder = GetFolder(_env);

        if (!Directory.Exists(folder))
            return new List<BackupFile>();

        return new DirectoryInfo(folder).GetFiles("payroll-*.db")
            .Where(f => IsValidName(f.Name))
            .OrderByDescending(f => f.CreationTime)
            .Select(f => new BackupFile(f.Name, f.Length, f.CreationTime))
            .ToList();
    }

    public async Task<string?> DeleteAsync(string name)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemDatabase))
            return "You do not have permission to delete backups.";

        if (!IsValidName(name))
            return "Invalid backup name.";

        string path = Path.Combine(GetFolder(_env), name);

        if (File.Exists(path))
            File.Delete(path);

        await _audit.LogAsync("backup.deleted", name);
        return null;
    }
}