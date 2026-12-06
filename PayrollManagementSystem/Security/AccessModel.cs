using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Security;

public static class Permissions
{
    public const string DashboardView = "dashboard.view";

    public const string EmployeesView = "employees.view";
    public const string EmployeesManage = "employees.manage";
    public const string DepartmentsView = "departments.view";
    public const string DepartmentsManage = "departments.manage";
    public const string AttendanceView = "attendance.view";
    public const string AttendanceManage = "attendance.manage";

    public const string SalaryManage = "salary.manage";
    public const string PayItemsManage = "payitems.manage";

    public const string PayrollView = "payroll.view";
    public const string PayrollProcess = "payroll.process";
    public const string PayrollPay = "payroll.pay";
    public const string PayslipsView = "payslips.view";
    public const string ContributionsView = "contributions.view";
    public const string ReportsView = "reports.view";

    public const string AccountsInvite = "accounts.invite";
    public const string SettingsPayroll = "settings.payroll";
    public const string SettingsAppearance = "settings.appearance";

    public const string TeamView = "team.view";
    public const string TeamAttendance = "team.attendance";

    public const string MyProfile = "my.profile";
    public const string MyProfileEdit = "my.profile.edit";
    public const string MyPayslips = "my.payslips";
    public const string MySalary = "my.salary";
    public const string MyAttendance = "my.attendance";

    // Leave, corrections and documents (employee side and HR side)
    public const string MyLeave = "my.leave";
    public const string LeaveApprove = "leave.approve";
    public const string LeaveManage = "leave.manage";
    public const string MyCorrections = "my.corrections";
    public const string CorrectionsReview = "corrections.review";
    public const string MyDocuments = "my.documents";
    public const string DocumentsManage = "documents.manage";

    // Reserved: the matching module is not built yet.
    //public const string OvertimeApprove = "overtime.approve";

    // Overtime
    public const string OvertimeApprove = "overtime.approve";
    public const string MyOvertime = "my.overtime";

    // System administration: only the Super Administrator.
    public const string SystemUsers = "system.users";
    public const string SystemAccess = "system.access";
    public const string SystemSecurity = "system.security";
    public const string SystemAudit = "system.audit";
    public const string SystemDatabase = "system.database";
}

public sealed record FeatureInfo(string Key, string Name, string Description, bool Built = true, bool Toggleable = true);

public sealed record PermissionInfo(
    string Key,
    string Feature,
    string Label,
    string Description,
    AppRole[] Defaults,
    bool SuperAdminOnly = false,
    bool Built = true);

public static class PermissionCatalog
{
    public static readonly IReadOnlyList<FeatureInfo> Features = new List<FeatureInfo>
    {
        new("dashboard", "Dashboard", "Payroll overview and quick actions."),
        new("employees", "Employee records", "Employee list, registration and editing."),
        new("departments", "Departments", "Department setup."),
        new("attendance", "Attendance", "Daily attendance records."),
        new("compensation", "Salary and pay items", "Salary changes, allowances, bonuses and deductions."),
        new("payroll", "Payroll processing", "Payroll runs, finalizing and payment tracking."),
        new("payslips", "Payslips", "Viewing and printing payslips for all employees."),
        new("contributions", "Government contributions", "SSS, PhilHealth, Pag-IBIG and tax preview."),
        new("reports", "Reports", "Payroll and HR reports with exports."),
        new("accounts", "Employee account access", "Access keys and password resets for employees."),
        new("settings", "Payroll and appearance settings", "Pay rules, company branding and look."),
        new("team", "Supervisor workspace", "Department team view for supervisors."),
        new("selfservice", "Employee self-service", "Employees view their own profile, payslips, salary and attendance."),
        new("leave", "Leave management", "Leave balances, requests and approvals."),
        new("corrections", "Attendance corrections", "Employees request corrections and HR reviews them."),
        new("documents", "Documents", "Company documents shared with employees."),
        //new("overtime", "Overtime management", "Overtime requests and approvals.", Built: false),
        new("overtime", "Overtime management", "Overtime requests and approvals. Approved overtime is added to payroll automatically."),
        new("system", "System administration", "Accounts, access control, security, audit and backups.", Built: true, Toggleable: false)
    };

    private static readonly AppRole[] HrOnly = { AppRole.HrAdmin };
    private static readonly AppRole[] SupervisorOnly = { AppRole.Supervisor };
    private static readonly AppRole[] HrAndSupervisor = { AppRole.HrAdmin, AppRole.Supervisor };
    private static readonly AppRole[] Nobody = Array.Empty<AppRole>();
    private static readonly AppRole[] Everyone = { AppRole.HrAdmin, AppRole.Supervisor, AppRole.Employee };

    public static readonly IReadOnlyList<PermissionInfo> All = new List<PermissionInfo>
    {
        new(Permissions.DashboardView, "dashboard", "View dashboard", "Payroll totals, pipeline and charts.", HrOnly),

        new(Permissions.EmployeesView, "employees", "View all employee records", "Open the employee list.", HrOnly),
        new(Permissions.EmployeesManage, "employees", "Manage employee records", "Register, edit and delete employees.", HrOnly),

        new(Permissions.DepartmentsView, "departments", "View departments", "Open the department list.", HrOnly),
        new(Permissions.DepartmentsManage, "departments", "Manage departments", "Add, edit and delete departments.", HrOnly),

        new(Permissions.AttendanceView, "attendance", "View all attendance", "Open daily attendance for every employee.", HrOnly),
        new(Permissions.AttendanceManage, "attendance", "Manage attendance", "Add, edit and delete attendance records.", HrOnly),

        new(Permissions.SalaryManage, "compensation", "Salary management", "Change salary rates and record raises.", HrOnly),
        new(Permissions.PayItemsManage, "compensation", "Allowance and deduction management", "Pay items and their assignment to employees.", HrOnly),

        new(Permissions.PayrollView, "payroll", "View payroll runs", "Open payroll runs and their figures.", HrOnly),
        new(Permissions.PayrollProcess, "payroll", "Process payroll", "Create, compute, finalize, reopen and delete runs.", HrOnly),
        new(Permissions.PayrollPay, "payroll", "Record payments", "Mark payroll runs as paid or unpaid.", HrOnly),

        new(Permissions.PayslipsView, "payslips", "Payslips for all employees", "View, print and generate payslips.", HrOnly),
        new(Permissions.ContributionsView, "contributions", "View contributions", "SSS, PhilHealth, Pag-IBIG and tax figures.", HrOnly),
        new(Permissions.ReportsView, "reports", "Payroll and HR reports", "Run and export all reports.", HrOnly),

        new(Permissions.AccountsInvite, "accounts", "Manage employee access", "Create employee accounts, issue access keys and reset passwords.", HrOnly),

        new(Permissions.SettingsPayroll, "settings", "Payroll settings", "Pay frequency, working hours and late rules.", HrOnly),
        new(Permissions.SettingsAppearance, "settings", "Company appearance", "Company name, logo, colors and font.", Nobody),

        new(Permissions.TeamView, "team", "View assigned department employees", "Members of the departments assigned to the supervisor, without salary.", SupervisorOnly),
        new(Permissions.TeamAttendance, "team", "View department attendance", "Attendance and summaries for the assigned departments.", SupervisorOnly),

        new(Permissions.MyProfile, "selfservice", "View own profile", "Own employee profile.", Everyone),
        new(Permissions.MyProfileEdit, "selfservice", "Update permitted personal information", "Own phone number and email.", Everyone),
        new(Permissions.MyPayslips, "selfservice", "View own payslips", "Own payslips from finalized payroll.", Everyone),
        new(Permissions.MySalary, "selfservice", "View own salary breakdown", "Own rate, pay items and latest payslip breakdown.", Everyone),
        new(Permissions.MyAttendance, "selfservice", "View own attendance", "Own attendance records.", Everyone),

        new(Permissions.MyLeave, "leave", "View leave balance and apply for leave", "Own leave balance, leave requests and cancelling pending requests.", Everyone),
        new(Permissions.LeaveApprove, "leave", "Approve leave requests", "Decide leave requests. HR sees everyone; supervisors see their departments.", HrAndSupervisor),
        new(Permissions.LeaveManage, "leave", "Manage leave types and balances", "Leave types and each employee's yearly entitlement.", HrOnly),

        new(Permissions.MyCorrections, "corrections", "Request attendance corrections", "Ask for a correction to an attendance record.", Everyone),
        new(Permissions.CorrectionsReview, "corrections", "Review attendance corrections", "Approve or reject correction requests. Approving updates attendance.", HrOnly),

        new(Permissions.MyDocuments, "documents", "Download permitted documents", "Documents shared with everyone or with the employee.", Everyone),
        new(Permissions.DocumentsManage, "documents", "Manage documents", "Upload, hide and delete company documents.", HrOnly),

        new(Permissions.MyOvertime, "overtime", "Request overtime", "Ask for overtime to be approved and paid.", Everyone),
        new(Permissions.OvertimeApprove, "overtime", "Approve overtime requests", "Decide overtime. HR sees everyone; supervisors see their departments. Approval adds the pay to payroll.", HrAndSupervisor),

        new(Permissions.SystemUsers, "system", "User and role management", "Create accounts and assign roles up to one level below the holder. Never includes the Super Administrator account.", Nobody),
        new(Permissions.SystemAccess, "system", "System settings: access control", "Feature switches and the permission matrix, except the administrative rows.", Nobody),
        new(Permissions.SystemSecurity, "system", "System settings: security, control center and backups", "Security rules, maintenance mode, signing users out, automatic backups and health checks.", Nobody),
        new(Permissions.SystemAudit, "system", "Audit logs", "View and export who did what, and when.", Nobody),
        new(Permissions.SystemDatabase, "system", "Database and backup administration", "Create, download and delete backups.", Nobody)
    };

    // These two must stay below the lists they are built from.
    private static readonly Dictionary<string, PermissionInfo> ByKey = All.ToDictionary(p => p.Key);
    private static readonly Dictionary<string, FeatureInfo> FeatureByKey = Features.ToDictionary(f => f.Key);

    public static PermissionInfo? Find(string key) =>
        ByKey.TryGetValue(key, out PermissionInfo? info) ? info : null;

    public static FeatureInfo? FindFeature(string key) =>
        FeatureByKey.TryGetValue(key, out FeatureInfo? info) ? info : null;
}

public static class RoleInfo
{
    public static string Name(AppRole role) => role switch
    {
        AppRole.SuperAdmin => "Super Administrator",
        AppRole.HrAdmin => "HR / Payroll Administrator",
        AppRole.Supervisor => "Department Supervisor",
        AppRole.Employee => "Employee",
        _ => role.ToString()
    };

    public static string Summary(AppRole role) => role switch
    {
        AppRole.SuperAdmin => "System administration: accounts, permissions, security, audit logs and backups.",
        AppRole.HrAdmin => "Restricted administrative access: employee records, payroll, salary and deductions, payslips, leave and reports.",
        AppRole.Supervisor => "Department access: the employees, attendance and leave requests of the assigned departments.",
        AppRole.Employee => "Self-service only: own profile, payslips, salary, attendance, leave, corrections and documents.",
        _ => ""
    };
}

public enum AccessRuleKind
{
    Public,
    Permission,
    Unmapped
}

public sealed record AccessRule(AccessRuleKind Kind, string? Permission);

// Which permission each page needs. Anything not listed is denied (except for the Super Administrator).
public static class AccessMap
{
    private static readonly (string Path, string? Permission)[] Rules =
    {
        ("/profile", null),
        ("/error", null),
        ("/not-found", null),

        ("/employees/create", Permissions.EmployeesManage),
        ("/employees/edit", Permissions.EmployeesManage),
        ("/employees", Permissions.EmployeesView),
        ("/departments", Permissions.DepartmentsView),
        ("/attendance", Permissions.AttendanceView),
        ("/payroll", Permissions.PayrollView),
        ("/payslips", Permissions.PayslipsView),
        ("/contributions", Permissions.ContributionsView),
        ("/reports", Permissions.ReportsView),
        ("/accounts", Permissions.AccountsInvite),
        ("/leave", Permissions.LeaveApprove),
        ("/corrections", Permissions.CorrectionsReview),
        ("/documents", Permissions.DocumentsManage),
        ("/overtime", Permissions.OvertimeApprove),
        ("/my/overtime", Permissions.MyOvertime),

        ("/settings/pay-items", Permissions.PayItemsManage),
        ("/settings/payroll", Permissions.SettingsPayroll),
        ("/settings/appearance", Permissions.SettingsAppearance),

        ("/team", Permissions.TeamView),

        ("/my/leave", Permissions.MyLeave),
        ("/my/corrections", Permissions.MyCorrections),
        ("/my/documents", Permissions.MyDocuments),
        ("/my", Permissions.MyProfile),

        ("/admin/users", Permissions.SystemUsers),
        ("/admin/access", Permissions.SystemAccess),
        ("/admin/system", Permissions.SystemSecurity),
        ("/admin/control", Permissions.SystemSecurity),
        ("/admin/audit", Permissions.SystemAudit)
    };

    private static readonly (string Path, string? Permission)[] Sorted =
        Rules.OrderByDescending(r => r.Path.Length).ToArray();

    public static string Normalize(string path)
    {
        string p = (path ?? "/").ToLowerInvariant();

        if (p.Length > 1 && p.EndsWith('/'))
            p = p.TrimEnd('/');

        return p.Length == 0 ? "/" : p;
    }

    public static bool IsRoot(string path) => Normalize(path) == "/";

    public static AccessRule Resolve(string path)
    {
        string p = Normalize(path);

        if (p == "/")
            return new AccessRule(AccessRuleKind.Permission, Permissions.DashboardView);

        foreach ((string rulePath, string? permission) in Sorted)
        {
            if (p == rulePath || p.StartsWith(rulePath + "/", StringComparison.Ordinal))
            {
                return permission is null
                    ? new AccessRule(AccessRuleKind.Public, null)
                    : new AccessRule(AccessRuleKind.Permission, permission);
            }
        }

        return new AccessRule(AccessRuleKind.Unmapped, null);
    }
}