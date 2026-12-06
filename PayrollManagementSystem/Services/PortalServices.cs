using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

// ===== Supervisor workspace =====

public sealed record TeamMember(int Id, string EmployeeNo, string Name, string Position, string Department,
    string Phone, string Email, bool IsActive, DateTime DateHired);

public sealed record TeamAttendanceRow(int EmployeeId, string Name, string Department, AttendanceStatus Status,
    TimeSpan? TimeIn, TimeSpan? TimeOut, double Hours, string Remarks);

public interface ITeamService
{
    Task<List<Department>> GetMyDepartmentsAsync();
    Task<List<TeamMember>> GetMembersAsync(int? departmentId);
    Task<List<TeamAttendanceRow>> GetAttendanceAsync(DateTime date, int? departmentId);
}

public sealed class TeamService : ITeamService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;

    public TeamService(IDbContextFactory<ApplicationDbContext> factory, UserSession session)
    {
        _factory = factory;
        _session = session;
    }

    // The departments assigned to the signed-in supervisor, read fresh from the database.
    private async Task<List<int>> MyDepartmentIdsAsync(ApplicationDbContext db)
    {
        await _session.EnsureAsync();

        return await db.SupervisorDepartments.AsNoTracking()
            .Where(s => s.UserAccountId == _session.AccountId)
            .Select(s => s.DepartmentId)
            .ToListAsync();
    }

    private static List<int> Scope(List<int> mine, int? departmentId) =>
        departmentId is int id ? mine.Where(m => m == id).ToList() : mine;

    public async Task<List<Department>> GetMyDepartmentsAsync()
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.TeamView))
            return new List<Department>();

        await using var db = await _factory.CreateDbContextAsync();
        List<int> mine = await MyDepartmentIdsAsync(db);

        return await db.Departments.AsNoTracking()
            .Where(d => mine.Contains(d.Id))
            .OrderBy(d => d.Name)
            .ToListAsync();
    }

    public async Task<List<TeamMember>> GetMembersAsync(int? departmentId)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.TeamView))
            return new List<TeamMember>();

        await using var db = await _factory.CreateDbContextAsync();
        List<int> scope = Scope(await MyDepartmentIdsAsync(db), departmentId);

        List<Employee> employees = await db.Employees.AsNoTracking()
            .Include(e => e.Department)
            .Where(e => e.DepartmentId != null && scope.Contains(e.DepartmentId.Value))
            .OrderBy(e => e.Lastname).ThenBy(e => e.Firstname)
            .ToListAsync();

        // Salary and pay details are never included.
        return employees.Select(e => new TeamMember(
            e.Id, $"EMP-{e.Id:D4}", $"{e.Lastname}, {e.Firstname}", e.Position,
            e.Department?.Name ?? "", e.Phonenumber, e.Email, e.IsActive, e.DateHired)).ToList();
    }

    public async Task<List<TeamAttendanceRow>> GetAttendanceAsync(DateTime date, int? departmentId)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.TeamAttendance))
            return new List<TeamAttendanceRow>();

        await using var db = await _factory.CreateDbContextAsync();
        List<int> scope = Scope(await MyDepartmentIdsAsync(db), departmentId);
        DateTime day = date.Date;

        List<AttendanceRecord> records = await db.AttendanceRecords.AsNoTracking()
            .Include(a => a.Employee).ThenInclude(e => e!.Department)
            .Where(a => a.Date == day && a.Employee!.DepartmentId != null && scope.Contains(a.Employee.DepartmentId.Value))
            .ToListAsync();

        return records
            .OrderBy(a => a.Employee!.Lastname).ThenBy(a => a.Employee!.Firstname)
            .Select(a => new TeamAttendanceRow(
                a.EmployeeId, $"{a.Employee!.Lastname}, {a.Employee.Firstname}",
                a.Employee.Department?.Name ?? "", a.Status, a.TimeIn, a.TimeOut, a.HoursWorked, a.Remarks))
            .ToList();
    }
}

// ===== Employee self-service =====

public sealed record MyProfile(int EmployeeId, string EmployeeNo, string FullName, string Position, string Department,
    DateTime DateHired, string Phone, string Email, bool IsActive);

public sealed record MyPayslipRow(int PayslipId, string Period, DateTime PayDate, decimal Gross, decimal Deductions,
    decimal Net, bool IsPaid);

public sealed record MyPayItemRow(string Name, PayItemKind Kind, decimal Amount, PayItemSchedule Schedule,
    DateTime StartDate, DateTime? EndDate);

public sealed record MySalaryView(PayType PayType, decimal Rate, List<MyPayItemRow> Items, Payslip? Latest, string LatestPeriod);

public sealed record MyAttendanceRow(DateTime Date, AttendanceStatus Status, TimeSpan? TimeIn, TimeSpan? TimeOut,
    double Hours, string Remarks);

public interface IMyPortalService
{
    Task<MyProfile?> GetProfileAsync();
    Task<string?> UpdateContactAsync(string phone, string email);
    Task<List<MyPayslipRow>> GetPayslipsAsync();
    Task<Payslip?> GetPayslipAsync(int payslipId);
    Task<MySalaryView?> GetSalaryAsync();
    Task<List<MyAttendanceRow>> GetAttendanceAsync(DateTime from, DateTime to);
}

public sealed class MyPortalService : IMyPortalService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public MyPortalService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
    }

    // The signed-in user's own employee id, or null when not allowed. Never taken from the page.
    private async Task<int?> OwnerAsync(string permission)
    {
        await _session.EnsureAsync();
        return _session.Can(permission) ? _session.EmployeeId : null;
    }

    public async Task<MyProfile?> GetProfileAsync()
    {
        if (await OwnerAsync(Permissions.MyProfile) is not int id)
            return null;

        await using var db = await _factory.CreateDbContextAsync();

        Employee? e = await db.Employees.AsNoTracking().Include(x => x.Department).FirstOrDefaultAsync(x => x.Id == id);

        return e is null
            ? null
            : new MyProfile(e.Id, $"EMP-{e.Id:D4}", $"{e.Firstname} {e.Lastname}", e.Position,
                e.Department?.Name ?? "", e.DateHired, e.Phonenumber, e.Email, e.IsActive);
    }

    public async Task<string?> UpdateContactAsync(string phone, string email)
    {
        if (await OwnerAsync(Permissions.MyProfileEdit) is not int id)
            return "You do not have permission to update your information.";

        string newPhone = (phone ?? "").Trim();
        string newEmail = (email ?? "").Trim();

        if (newPhone.Length == 0 || newPhone.Length > 50 || newPhone.Any(c => !(char.IsDigit(c) || " +-()".Contains(c))))
            return "Enter a valid phone number.";

        if (newEmail.Length > 100
            || (newEmail.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(newEmail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")))
            return "Enter a valid email address, or leave it empty.";

        await using var db = await _factory.CreateDbContextAsync();

        Employee? employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null)
            return "Your employee record was not found.";

        // Only these two fields can ever be changed from the portal.
        employee.Phonenumber = newPhone;
        employee.Email = newEmail;
        await db.SaveChangesAsync();

        await _audit.LogAsync("profile.updated", $"EMP-{id:D4}", "Contact details.");
        return null;
    }

    public async Task<List<MyPayslipRow>> GetPayslipsAsync()
    {
        if (await OwnerAsync(Permissions.MyPayslips) is not int id)
            return new List<MyPayslipRow>();

        await using var db = await _factory.CreateDbContextAsync();

        List<Payslip> payslips = await db.Payslips.AsNoTracking()
            .Include(p => p.PayrollRun)
            .Where(p => p.EmployeeId == id && p.PayrollRun!.Status == PayrollStatus.Finalized)
            .OrderByDescending(p => p.PayrollRun!.PeriodEnd)
            .ToListAsync();

        return payslips.Select(p => new MyPayslipRow(
            p.Id,
            $"{p.PayrollRun!.PeriodStart:MMM dd} - {p.PayrollRun.PeriodEnd:MMM dd, yyyy}",
            p.PayrollRun.PayDate, p.GrossPay, p.TotalDeductions, p.NetPay, p.PayrollRun.PaidAt.HasValue)).ToList();
    }

    public async Task<Payslip?> GetPayslipAsync(int payslipId)
    {
        if (await OwnerAsync(Permissions.MyPayslips) is not int id)
            return null;

        await using var db = await _factory.CreateDbContextAsync();

        // Only your own payslip, and only once its payroll run is finalized.
        return await db.Payslips.AsNoTracking()
            .Include(p => p.Lines)
            .Include(p => p.PayrollRun)
            .FirstOrDefaultAsync(p => p.Id == payslipId && p.EmployeeId == id && p.PayrollRun!.Status == PayrollStatus.Finalized);
    }

    public async Task<MySalaryView?> GetSalaryAsync()
    {
        if (await OwnerAsync(Permissions.MySalary) is not int id)
            return null;

        await using var db = await _factory.CreateDbContextAsync();
        DateTime today = DateTime.Today;

        Employee? employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null)
            return null;

        List<EmployeePayItem> assigned = await db.EmployeePayItems.AsNoTracking()
            .Include(p => p.PayItemType)
            .Where(p => p.EmployeeId == id)
            .ToListAsync();

        List<MyPayItemRow> items = assigned
            .Where(p => p.PayItemType is { IsActive: true } && (p.EndDate == null || p.EndDate.Value.Date >= today))
            .OrderBy(p => p.PayItemType!.Kind).ThenBy(p => p.PayItemType!.Name)
            .Select(p => new MyPayItemRow(p.PayItemType!.Name, p.PayItemType.Kind, p.Amount, p.Schedule, p.StartDate, p.EndDate))
            .ToList();

        Payslip? latest = await db.Payslips.AsNoTracking()
            .Include(p => p.Lines)
            .Include(p => p.PayrollRun)
            .Where(p => p.EmployeeId == id && p.PayrollRun!.Status == PayrollStatus.Finalized)
            .OrderByDescending(p => p.PayrollRun!.PeriodEnd)
            .FirstOrDefaultAsync();

        string period = latest?.PayrollRun is null
            ? ""
            : $"{latest.PayrollRun.PeriodStart:MMM dd} - {latest.PayrollRun.PeriodEnd:MMM dd, yyyy}";

        return new MySalaryView(employee.PayType, employee.BasicSalary, items, latest, period);
    }

    public async Task<List<MyAttendanceRow>> GetAttendanceAsync(DateTime from, DateTime to)
    {
        if (await OwnerAsync(Permissions.MyAttendance) is not int id)
            return new List<MyAttendanceRow>();

        DateTime start = from.Date;
        DateTime end = to.Date;

        if (end < start || (end - start).TotalDays > 92)
            return new List<MyAttendanceRow>();

        await using var db = await _factory.CreateDbContextAsync();

        List<AttendanceRecord> records = await db.AttendanceRecords.AsNoTracking()
            .Where(a => a.EmployeeId == id && a.Date >= start && a.Date <= end)
            .OrderByDescending(a => a.Date)
            .ToListAsync();

        return records.Select(a => new MyAttendanceRow(a.Date, a.Status, a.TimeIn, a.TimeOut, a.HoursWorked, a.Remarks)).ToList();
    }
}