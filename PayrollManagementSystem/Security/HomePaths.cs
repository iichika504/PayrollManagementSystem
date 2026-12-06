namespace PayrollManagementSystem.Security;

public static class HomePaths
{
    // The first page a user is allowed to open, in priority order.
    public static string Resolve(Func<string, bool> can)
    {
        if (can(Permissions.DashboardView)) return "/";
        if (can(Permissions.SystemUsers)) return "/admin/users";
        if (can(Permissions.TeamView)) return "/team";
        if (can(Permissions.MyProfile)) return "/my";
        if (can(Permissions.EmployeesView)) return "/employees";
        if (can(Permissions.PayrollView)) return "/payroll";
        return "/profile";
    }
}