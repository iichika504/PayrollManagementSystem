using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Security;

public interface IPermissionService
{
    bool IsFeatureEnabled(string feature);
    bool IsGranted(AppRole role, string permission);
    bool GrantValue(AppRole role, string permission);
    Task ReloadAsync();
    Task SetGrantAsync(AppRole role, string permission, bool granted);
    Task SetFeatureAsync(string feature, bool enabled);
    Task ResetDefaultsAsync();
}

// Keeps the access settings in memory so every check is instant. Changes are saved, then reloaded.
public sealed class PermissionService : IPermissionService
{
    private sealed record Snapshot(Dictionary<string, bool> Features, HashSet<string> Grants);

    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile Snapshot _snapshot = new(new Dictionary<string, bool>(), new HashSet<string>());

    public PermissionService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    private static string GrantKey(AppRole role, string permission) => $"{(int)role}|{permission}";

    public bool IsFeatureEnabled(string feature)
    {
        FeatureInfo? info = PermissionCatalog.FindFeature(feature);

        if (info is null || !info.Built)
            return false;

        if (!info.Toggleable)
            return true;

        return !_snapshot.Features.TryGetValue(feature, out bool enabled) || enabled;
    }

    public bool IsGranted(AppRole role, string permission)
    {
        PermissionInfo? info = PermissionCatalog.Find(permission);

        if (info is null || !info.Built)
            return false;

        if (!IsFeatureEnabled(info.Feature))
            return false;

        if (role == AppRole.SuperAdmin)
            return true;

        if (info.SuperAdminOnly)
            return false;

        return _snapshot.Grants.Contains(GrantKey(role, permission));
    }

    // The stored value, ignoring feature switches. Used by the permission matrix.
    public bool GrantValue(AppRole role, string permission) =>
        _snapshot.Grants.Contains(GrantKey(role, permission));

    public async Task ReloadAsync()
    {
        await _lock.WaitAsync();

        try
        {
            await using var db = await _factory.CreateDbContextAsync();

            var flags = await db.FeatureFlags.AsNoTracking().ToListAsync();
            var grants = await db.RolePermissions.AsNoTracking().Where(p => p.Granted).ToListAsync();

            _snapshot = new Snapshot(
                flags.ToDictionary(f => f.Key, f => f.Enabled),
                grants.Select(g => GrantKey(g.Role, g.Permission)).ToHashSet());
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SetGrantAsync(AppRole role, string permission, bool granted)
    {
        PermissionInfo? info = PermissionCatalog.Find(permission);

        if (info is null || info.SuperAdminOnly || !info.Built || role == AppRole.SuperAdmin)
            return;

        await using (var db = await _factory.CreateDbContextAsync())
        {
            var row = await db.RolePermissions.FirstOrDefaultAsync(r => r.Role == role && r.Permission == permission);

            if (row is null)
                db.RolePermissions.Add(new RolePermission { Role = role, Permission = permission, Granted = granted });
            else
                row.Granted = granted;

            await db.SaveChangesAsync();
        }

        await ReloadAsync();
    }

    public async Task SetFeatureAsync(string feature, bool enabled)
    {
        FeatureInfo? info = PermissionCatalog.FindFeature(feature);

        if (info is null || !info.Built || !info.Toggleable)
            return;

        await using (var db = await _factory.CreateDbContextAsync())
        {
            var row = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == feature);

            if (row is null)
                db.FeatureFlags.Add(new FeatureFlag { Key = feature, Enabled = enabled });
            else
                row.Enabled = enabled;

            await db.SaveChangesAsync();
        }

        await ReloadAsync();
    }

    public async Task ResetDefaultsAsync()
    {
        await using (var db = await _factory.CreateDbContextAsync())
        {
            var grants = await db.RolePermissions.ToListAsync();
            var flags = await db.FeatureFlags.ToListAsync();

            foreach (RolePermission row in grants)
            {
                PermissionInfo? info = PermissionCatalog.Find(row.Permission);
                row.Granted = info is not null && info.Built && !info.SuperAdminOnly && info.Defaults.Contains(row.Role);
            }

            foreach (FeatureFlag flag in flags)
            {
                FeatureInfo? info = PermissionCatalog.FindFeature(flag.Key);
                flag.Enabled = info?.Built ?? false;
            }

            await db.SaveChangesAsync();
        }

        await ReloadAsync();
    }
}