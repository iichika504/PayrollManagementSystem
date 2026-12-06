using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

public sealed record UserPreferences(int Theme, bool Compact, bool ReduceMotion, bool SidebarCollapsed);

public interface IPreferenceService
{
    Task<UserPreferences?> LoadAsync();
    Task SaveAsync(UserPreferences preferences);
}

// Saves the signed-in user's look-and-feel settings on their account.
// It never touches the security stamp, so saving a preference never signs anyone out.
public sealed class PreferenceService : IPreferenceService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;

    public PreferenceService(IDbContextFactory<ApplicationDbContext> factory, UserSession session)
    {
        _factory = factory;
        _session = session;
    }

    public async Task<UserPreferences?> LoadAsync()
    {
        await _session.EnsureAsync();

        if (!_session.IsAuthenticated)
            return null;

        await using var db = await _factory.CreateDbContextAsync();

        return await db.UserAccounts
            .AsNoTracking()
            .Where(a => a.Id == _session.AccountId)
            .Select(a => new UserPreferences(a.ThemePreference, a.CompactDensity, a.ReduceMotion, a.SidebarCollapsed))
            .FirstOrDefaultAsync();
    }

    public async Task SaveAsync(UserPreferences preferences)
    {
        await _session.EnsureAsync();

        if (!_session.IsAuthenticated)
            return;

        int theme = Math.Clamp(preferences.Theme, 0, 2);
        bool compact = preferences.Compact;
        bool reduceMotion = preferences.ReduceMotion;
        bool collapsed = preferences.SidebarCollapsed;

        await using var db = await _factory.CreateDbContextAsync();

        await db.UserAccounts
            .Where(a => a.Id == _session.AccountId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.ThemePreference, theme)
                .SetProperty(a => a.CompactDensity, compact)
                .SetProperty(a => a.ReduceMotion, reduceMotion)
                .SetProperty(a => a.SidebarCollapsed, collapsed));
    }
}