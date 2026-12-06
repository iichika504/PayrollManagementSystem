using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Security;

public sealed class UserSession : IDisposable
{
    private readonly AuthenticationStateProvider _auth;
    private readonly IPermissionService _permissions;
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private bool _loaded;

    public bool IsAuthenticated { get; private set; }
    public int AccountId { get; private set; }
    public string Username { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public AppRole Role { get; private set; } = AppRole.Employee;
    public int? EmployeeId { get; private set; }
    public IReadOnlyList<int> DepartmentIds { get; private set; } = Array.Empty<int>();

    public event Action? Changed;

    public UserSession(
        AuthenticationStateProvider auth,
        IPermissionService permissions,
        IDbContextFactory<ApplicationDbContext> factory)
    {
        _auth = auth;
        _permissions = permissions;
        _factory = factory;

        _auth.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    public bool IsSuperAdmin => IsAuthenticated && Role == AppRole.SuperAdmin;

    public bool Can(string permission) => IsAuthenticated && _permissions.IsGranted(Role, permission);

    // Where this user lands after sign-in.
    public string HomePath => HomePaths.Resolve(Can);

    /* Where this user lands after sign-in.
    public string HomePath
    {
        get
        {
            if (Can(Permissions.DashboardView)) return "/";
            if (Can(Permissions.SystemUsers)) return "/admin/users";
            if (Can(Permissions.TeamView)) return "/team";
            if (Can(Permissions.MyProfile)) return "/my";
            if (Can(Permissions.EmployeesView)) return "/employees";
            if (Can(Permissions.PayrollView)) return "/payroll";
            return "/profile";
        }
    }
    */

    private void OnAuthenticationStateChanged(Task<AuthenticationState> task)
    {
        _loaded = false;
        Changed?.Invoke();
    }

    public async Task EnsureAsync()
    {
        if (_loaded)
            return;

        AuthenticationState state = await _auth.GetAuthenticationStateAsync();
        ClaimsPrincipal user = state.User;

        bool valid = user.Identity?.IsAuthenticated == true
            && int.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int id)
            && Enum.TryParse(user.FindFirst(ClaimTypes.Role)?.Value, out AppRole role)
            && Enum.IsDefined(role);

        if (!valid)
        {
            IsAuthenticated = false;
            AccountId = 0;
            Username = "";
            DisplayName = "";
            EmployeeId = null;
            DepartmentIds = Array.Empty<int>();
            _loaded = true;
            return;
        }

        int accountId = int.Parse(user.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        AppRole accountRole = Enum.Parse<AppRole>(user.FindFirst(ClaimTypes.Role)!.Value);

        AccountId = accountId;
        Role = accountRole;
        Username = user.FindFirst(ClaimTypes.Name)?.Value ?? "";
        DisplayName = user.FindFirst("display_name")?.Value ?? Username;
        EmployeeId = int.TryParse(user.FindFirst("employee_id")?.Value, out int employeeId) ? employeeId : null;

        if (accountRole == AppRole.Supervisor)
        {
            await using var db = await _factory.CreateDbContextAsync();

            DepartmentIds = await db.SupervisorDepartments
                .AsNoTracking()
                .Where(s => s.UserAccountId == accountId)
                .Select(s => s.DepartmentId)
                .ToListAsync();
        }
        else
        {
            DepartmentIds = Array.Empty<int>();
        }

        IsAuthenticated = true;
        _loaded = true;
    }

    public void Dispose()
    {
        _auth.AuthenticationStateChanged -= OnAuthenticationStateChanged;
    }
}

// Throws or returns a message when the signed-in user lacks a permission.
public sealed class PermissionGuard
{
    private readonly UserSession _session;

    public PermissionGuard(UserSession session)
    {
        _session = session;
    }

    public async Task<bool> HasAsync(string permission)
    {
        await _session.EnsureAsync();
        return _session.Can(permission);
    }

    public async Task RequireAsync(string permission, string action)
    {
        if (!await HasAsync(permission))
            throw new UnauthorizedAccessException($"You do not have permission to {action}.");
    }

    public async Task<string?> DenyMessageAsync(string permission, string action) =>
        await HasAsync(permission) ? null : $"You do not have permission to {action}.";
}