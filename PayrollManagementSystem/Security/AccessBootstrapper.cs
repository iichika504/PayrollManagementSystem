using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Security;

public sealed class AccessBootstrapper
{
    public const string AdminUsername = "superadmin";
    public const string KeyFileName = "superadmin-key.txt";
    public const string RecoveryTriggerFileName = "reset-superadmin.txt";

    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly IPermissionService _permissions;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<AccessBootstrapper> _logger;

    public AccessBootstrapper(
        IDbContextFactory<ApplicationDbContext> factory,
        IPermissionService permissions,
        IWebHostEnvironment env,
        ILogger<AccessBootstrapper> logger)
    {
        _factory = factory;
        _permissions = permissions;
        _env = env;
        _logger = logger;
    }

    public async Task RunAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();

        SecuritySettings? settings = await db.SecuritySettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (settings is null)
        {
            settings = new SecuritySettings();
            db.SecuritySettings.Add(settings);
        }

        // Feature switches: add any that are missing.
        var flags = await db.FeatureFlags.ToListAsync();
        foreach (FeatureInfo feature in PermissionCatalog.Features)
        {
            if (!flags.Any(f => f.Key == feature.Key))
                db.FeatureFlags.Add(new FeatureFlag { Key = feature.Key, Enabled = feature.Built });
        }

        // Permissions: add any that are missing, with their defaults. Existing choices are never overwritten.
        var grants = await db.RolePermissions.ToListAsync();
        AppRole[] roles = { AppRole.HrAdmin, AppRole.Supervisor, AppRole.Employee };

        foreach (AppRole role in roles)
        {
            foreach (PermissionInfo permission in PermissionCatalog.All.Where(p => !p.SuperAdminOnly))
            {
                if (!grants.Any(g => g.Role == role && g.Permission == permission.Key))
                {
                    db.RolePermissions.Add(new RolePermission
                    {
                        Role = role,
                        Permission = permission.Key,
                        Granted = permission.Built && permission.Defaults.Contains(role)
                    });
                }
            }
        }

        await db.SaveChangesAsync();

        if (settings.CatalogVersion < 3)
        {
            bool first = settings.CatalogVersion < 2;

            string[] upgraded = first
                ? new[]
                {
                    Permissions.MyLeave, Permissions.MyCorrections, Permissions.MyDocuments,
                    Permissions.LeaveManage, Permissions.LeaveApprove,
                    Permissions.OvertimeApprove, Permissions.MyOvertime
                }
                : new[] { Permissions.OvertimeApprove, Permissions.MyOvertime };

            string[] featureKeys = first ? new[] { "leave", "overtime" } : new[] { "overtime" };

            List<RolePermission> upgradedRows = await db.RolePermissions
                .Where(r => upgraded.Contains(r.Permission))
                .ToListAsync();

            foreach (RolePermission row in upgradedRows)
            {
                PermissionInfo? info = PermissionCatalog.Find(row.Permission);
                row.Granted = info is not null && info.Built && info.Defaults.Contains(row.Role);
            }

            foreach (string featureKey in featureKeys)
            {
                FeatureFlag? flag = flags.FirstOrDefault(f => f.Key == featureKey);
                if (flag is not null)
                    flag.Enabled = true;
            }

            settings.CatalogVersion = 3;
            await db.SaveChangesAsync();
        }

        await _permissions.ReloadAsync();

        await EnsureSuperAdminAsync(db, settings);
    }

    private async Task EnsureSuperAdminAsync(ApplicationDbContext db, SecuritySettings settings)
    {
        string triggerPath = Path.Combine(_env.ContentRootPath, RecoveryTriggerFileName);
        bool recoveryRequested = File.Exists(triggerPath);

        UserAccount? admin = await db.UserAccounts.FirstOrDefaultAsync(a => a.Role == AppRole.SuperAdmin);

        if (admin is null)
        {
            admin = new UserAccount
            {
                Username = AdminUsername,
                UsernameNormalized = AdminUsername.ToUpperInvariant(),
                DisplayName = "Super Administrator",
                Role = AppRole.SuperAdmin,
                Status = AccountStatus.PendingActivation,
                CreatedBy = "system"
            };

            db.UserAccounts.Add(admin);
            await db.SaveChangesAsync();
        }

        bool pending = admin.Status == AccountStatus.PendingActivation;

        if (!pending && !recoveryRequested)
            return;

        if (admin.Status == AccountStatus.Disabled)
            admin.Status = string.IsNullOrEmpty(admin.PasswordHash) ? AccountStatus.PendingActivation : AccountStatus.Active;

        var open = await db.AccessKeys
            .Where(k => k.UserAccountId == admin.Id && k.UsedAt == null && k.RevokedAt == null)
            .ToListAsync();

        foreach (AccessKey old in open)
            old.RevokedAt = DateTime.UtcNow;

        // A first-time key stays valid for a day, so you can restart the app while setting up.
        int minutes = pending ? 24 * 60 : settings.KeyExpiryMinutes;
        string key = AccessKeyHelper.Generate();
        DateTime expires = DateTime.UtcNow.AddMinutes(minutes);

        db.AccessKeys.Add(new AccessKey
        {
            UserAccountId = admin.Id,
            Purpose = pending ? KeyPurpose.Activation : KeyPurpose.PasswordReset,
            KeyHash = AccessKeyHelper.Hash(AccessKeyHelper.Normalize(key)),
            ExpiresAt = expires,
            CreatedBy = "system"
        });

        db.AuditLogs.Add(new AuditLog
        {
            Username = "system",
            Action = pending ? "superadmin.setup" : "superadmin.recovery",
            Target = AdminUsername,
            Details = "An access key was issued at the server."
        });

        await db.SaveChangesAsync();

        string message =
            $"Super Administrator {(pending ? "setup" : "recovery")}\r\n" +
            $"Username: {AdminUsername}\r\n" +
            $"Access key: {key}\r\n" +
            $"Valid until: {expires.ToLocalTime():yyyy-MM-dd HH:mm}\r\n" +
            "Open /account/activate in the browser, enter the username and key, then choose a password.\r\n" +
            "This file is deleted automatically once the key is used.";

        try
        {
            await File.WriteAllTextAsync(Path.Combine(_env.ContentRootPath, KeyFileName), message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not write {File}: {Message}", KeyFileName, ex.Message);
        }

        _logger.LogWarning(
            "SUPER ADMINISTRATOR ACCESS KEY - username: {Username}  key: {Key}  (valid until {Expires:yyyy-MM-dd HH:mm}). Open /account/activate.",
            AdminUsername, key, expires.ToLocalTime());

        try
        {
            if (File.Exists(triggerPath))
                File.Delete(triggerPath);
        }
        catch (Exception)
        {
            // If the trigger file cannot be removed, delete it by hand so a new key is not issued at every start.
        }
    }
}