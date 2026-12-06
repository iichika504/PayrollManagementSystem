using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Services;

namespace PayrollManagementSystem.Security;

public sealed class SessionValidator
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly SystemState _state;
    private readonly IPermissionService _permissions;
    private readonly ConcurrentDictionary<string, (bool Valid, DateTime Expires)> _cache = new();

    public SessionValidator(IDbContextFactory<ApplicationDbContext> factory, SystemState state, IPermissionService permissions)
    {
        _factory = factory;
        _state = state;
        _permissions = permissions;
    }

    // True while the account is active, its security stamp has not changed, and maintenance mode allows it.
    public async Task<bool> IsValidAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
            return false;

        // During maintenance only accounts holding the security permission (you) stay signed in.
        if (_state.Maintenance)
        {
            bool exempt = Enum.TryParse(principal.FindFirst(ClaimTypes.Role)?.Value, out AppRole role)
                          && _permissions.IsGranted(role, Permissions.SystemSecurity);

            if (!exempt)
                return false;
        }

        if (!int.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int id))
            return false;

        string? stamp = principal.FindFirst("stamp")?.Value;
        if (string.IsNullOrEmpty(stamp))
            return false;

        string key = $"{id}:{stamp}";

        if (_cache.TryGetValue(key, out var hit) && hit.Expires > DateTime.UtcNow)
            return hit.Valid;

        await using var db = await _factory.CreateDbContextAsync();

        bool valid = await db.UserAccounts.AsNoTracking().AnyAsync(a =>
            a.Id == id
            && a.Status == AccountStatus.Active
            && a.SecurityStamp == stamp
            && (a.Role != AppRole.Employee || a.Employee == null || a.Employee.IsActive));

        if (_cache.Count > 500)
            _cache.Clear();

        _cache[key] = (valid, DateTime.UtcNow.AddSeconds(10));
        return valid;
    }
}

public sealed class AppAuthenticationStateProvider : RevalidatingServerAuthenticationStateProvider
{
    private readonly SessionValidator _validator;

    public AppAuthenticationStateProvider(ILoggerFactory loggerFactory, SessionValidator validator)
        : base(loggerFactory)
    {
        _validator = validator;
    }

    protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(30);

    protected override Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState,
        CancellationToken cancellationToken) =>
        _validator.IsValidAsync(authenticationState.User);
}