using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

public sealed record PersonOption(int Id, string Name);

public static class SelfServiceRules
{
    // Working days between two dates, counting every day except Sunday.
    public static decimal CountDays(DateTime start, DateTime end)
    {
        decimal days = 0;

        for (DateTime d = start.Date; d <= end.Date; d = d.AddDays(1))
        {
            if (d.DayOfWeek != DayOfWeek.Sunday)
                days++;
        }

        return days;
    }

    public static string Cut(string? value, int max)
    {
        string text = (value ?? "").Trim();
        return text.Length <= max ? text : text.Substring(0, max);
    }
}

// Which employees an approver may see: everyone (HR) or only their departments (supervisor).
internal static class ApproverScope
{
    public static async Task<(bool All, List<int> Departments)?> ResolveAsync(UserSession session, ApplicationDbContext db)
    {
        await session.EnsureAsync();

        if (!session.IsAuthenticated)
            return null;

        if (session.Role is AppRole.SuperAdmin or AppRole.HrAdmin)
            return (true, new List<int>());

        if (session.Role == AppRole.Supervisor)
        {
            List<int> ids = await db.SupervisorDepartments.AsNoTracking()
                .Where(s => s.UserAccountId == session.AccountId)
                .Select(s => s.DepartmentId)
                .ToListAsync();

            return (false, ids);
        }

        return null;
    }
}

// ===================================================== Leave =====================================================

public sealed record LeaveBalanceRow(int LeaveTypeId, string TypeName, bool IsPaid, decimal Entitlement, decimal Used, decimal Pending)
{
    public decimal Available => Entitlement - Used - Pending;
}

public sealed record LeaveRequestRow(int Id, string EmployeeName, string Department, string TypeName, DateTime Start,
    DateTime End, decimal Days, string Reason, RequestStatus Status, DateTime RequestedAt, string DecidedBy, string DecisionNote);

public interface ILeaveService
{
    Task<List<LeaveType>> GetTypesAsync(bool activeOnly);
    Task<List<LeaveBalanceRow>> GetMyBalancesAsync(int year);
    Task<List<LeaveRequestRow>> GetMyRequestsAsync();
    Task<string?> ApplyAsync(int leaveTypeId, DateTime start, DateTime end, string reason);
    Task<string?> CancelMineAsync(int requestId);

    Task<List<LeaveRequestRow>> GetRequestsAsync(RequestStatus? status);
    Task<string?> DecideAsync(int requestId, bool approve, string note);

    Task<List<PersonOption>> GetEmployeeOptionsAsync();
    Task<List<LeaveBalanceRow>> GetBalancesForAsync(int employeeId, int year);
    Task<string?> SetEntitlementAsync(int employeeId, int leaveTypeId, int year, decimal days);
    Task<string?> SaveTypeAsync(LeaveType type);
}

public sealed class LeaveService : ILeaveService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public LeaveService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
    }

    private async Task<bool> AllowedAsync(string permission)
    {
        await _session.EnsureAsync();
        return _session.Can(permission);
    }

    // Creates this year's balances from the leave types' default days, once.
    // Creates this year's balances from the leave types' default days, once.
    // It uses its own connection, so a duplicate created at the same moment can never abort the caller's transaction.
    private async Task EnsureBalancesAsync(int employeeId, int year)
    {
        await using var db = await _factory.CreateDbContextAsync();

        List<LeaveType> types = await db.LeaveTypes.Where(t => t.IsActive).ToListAsync();
        List<int> have = await db.LeaveBalances
            .Where(b => b.EmployeeId == employeeId && b.Year == year)
            .Select(b => b.LeaveTypeId)
            .ToListAsync();

        bool added = false;

        foreach (LeaveType type in types.Where(t => !have.Contains(t.Id)))
        {
            db.LeaveBalances.Add(new LeaveBalance
            {
                EmployeeId = employeeId,
                LeaveTypeId = type.Id,
                Year = year,
                Entitlement = type.DefaultDays
            });
            added = true;
        }

        if (!added)
            return;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another request created the same balances at the same moment. They exist now.
        }
    }

    private async Task<List<LeaveBalanceRow>> BuildBalancesAsync(ApplicationDbContext db, int employeeId, int year)
    {
        await EnsureBalancesAsync(employeeId, year);

        DateTime yearStart = new DateTime(year, 1, 1);
        DateTime yearEnd = new DateTime(year + 1, 1, 1);

        List<LeaveBalance> balances = await db.LeaveBalances.AsNoTracking()
            .Include(b => b.LeaveType)
            .Where(b => b.EmployeeId == employeeId && b.Year == year)
            .ToListAsync();

        List<LeaveRequest> requests = await db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.StartDate >= yearStart && r.StartDate < yearEnd
                        && (r.Status == RequestStatus.Approved || r.Status == RequestStatus.Pending))
            .ToListAsync();

        return balances
            .Where(b => b.LeaveType is { IsActive: true })
            .OrderBy(b => b.LeaveType!.Name)
            .Select(b => new LeaveBalanceRow(
                b.LeaveTypeId, b.LeaveType!.Name, b.LeaveType.IsPaid, b.Entitlement,
                requests.Where(r => r.LeaveTypeId == b.LeaveTypeId && r.Status == RequestStatus.Approved).Sum(r => r.Days),
                requests.Where(r => r.LeaveTypeId == b.LeaveTypeId && r.Status == RequestStatus.Pending).Sum(r => r.Days)))
            .ToList();
    }

    private static LeaveRequestRow ToRow(LeaveRequest r) => new(
        r.Id,
        r.Employee is null ? "" : $"{r.Employee.Lastname}, {r.Employee.Firstname}",
        r.Employee?.Department?.Name ?? "",
        r.LeaveType?.Name ?? "",
        r.StartDate, r.EndDate, r.Days, r.Reason, r.Status, r.RequestedAt, r.DecidedBy, r.DecisionNote);

    // ----- Employee -----

    public async Task<List<LeaveType>> GetTypesAsync(bool activeOnly)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.MyLeave) && !_session.Can(Permissions.LeaveManage) && !_session.Can(Permissions.LeaveApprove))
            return new List<LeaveType>();

        await using var db = await _factory.CreateDbContextAsync();

        IQueryable<LeaveType> query = db.LeaveTypes.AsNoTracking();
        if (activeOnly)
            query = query.Where(t => t.IsActive);

        return await query.OrderBy(t => t.Name).ToListAsync();
    }

    public async Task<List<LeaveBalanceRow>> GetMyBalancesAsync(int year)
    {
        if (!await AllowedAsync(Permissions.MyLeave) || _session.EmployeeId is not int id)
            return new List<LeaveBalanceRow>();

        await using var db = await _factory.CreateDbContextAsync();
        return await BuildBalancesAsync(db, id, year);
    }

    public async Task<List<LeaveRequestRow>> GetMyRequestsAsync()
    {
        if (!await AllowedAsync(Permissions.MyLeave) || _session.EmployeeId is not int id)
            return new List<LeaveRequestRow>();

        await using var db = await _factory.CreateDbContextAsync();

        List<LeaveRequest> rows = await db.LeaveRequests.AsNoTracking()
            .Include(r => r.LeaveType)
            .Where(r => r.EmployeeId == id)
            .OrderByDescending(r => r.RequestedAt)
            .Take(200)
            .ToListAsync();

        return rows.Select(ToRow).ToList();
    }

    public async Task<string?> ApplyAsync(int leaveTypeId, DateTime start, DateTime end, string reason)
    {
        if (!await AllowedAsync(Permissions.MyLeave) || _session.EmployeeId is not int id)
            return "Leave requests are not available for your account.";

        start = start.Date;
        end = end.Date;
        string text = (reason ?? "").Trim();

        if (end < start) return "The end date cannot be before the start date.";
        if (start.Year != end.Year) return "A request cannot span two years. Please file one request for each year.";
        if (start < DateTime.Today.AddDays(-30)) return "Leave can only be filed up to 30 days after the fact.";
        if (start > DateTime.Today.AddYears(1)) return "That date is too far ahead.";
        if (text.Length == 0) return "Please give a short reason.";
        if (text.Length > 300) return "The reason is too long (300 characters at most).";

        decimal days = SelfServiceRules.CountDays(start, end);
        if (days <= 0) return "That period has no working days (Sundays are not counted).";

        await using var db = await _factory.CreateDbContextAsync();

        LeaveType? type = await db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == leaveTypeId && t.IsActive);
        if (type is null) return "Choose a leave type.";

        Employee? employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null || !employee.IsActive) return "Your employee record is not active.";

        bool overlap = await db.LeaveRequests.AnyAsync(r =>
            r.EmployeeId == id
            && (r.Status == RequestStatus.Pending || r.Status == RequestStatus.Approved)
            && r.StartDate <= end && r.EndDate >= start);

        if (overlap) return "You already have a leave request for some of those dates.";

        if (type.IsPaid)
        {
            List<LeaveBalanceRow> balances = await BuildBalancesAsync(db, id, start.Year);
            LeaveBalanceRow? balance = balances.FirstOrDefault(b => b.LeaveTypeId == type.Id);
            decimal available = balance?.Available ?? 0m;

            if (days > available)
                return $"Not enough balance: you have {available:0.#} day(s) available for {type.Name}.";
        }

        db.LeaveRequests.Add(new LeaveRequest
        {
            EmployeeId = id,
            LeaveTypeId = type.Id,
            StartDate = start,
            EndDate = end,
            Days = days,
            Reason = text,
            Status = RequestStatus.Pending
        });

        await db.SaveChangesAsync();
        await _audit.LogAsync("leave.requested", type.Name, $"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}, {days:0.#} day(s).");
        return null;
    }

    public async Task<string?> CancelMineAsync(int requestId)
    {
        if (!await AllowedAsync(Permissions.MyLeave) || _session.EmployeeId is not int id)
            return "Leave requests are not available for your account.";

        await using var db = await _factory.CreateDbContextAsync();

        LeaveRequest? request = await db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.EmployeeId == id);
        if (request is null) return "Request not found.";
        if (request.Status != RequestStatus.Pending) return "Only pending requests can be cancelled.";

        request.Status = RequestStatus.Cancelled;
        request.DecidedAt = DateTime.UtcNow;
        request.DecidedBy = _session.Username;
        await db.SaveChangesAsync();

        await _audit.LogAsync("leave.cancelled", $"Request #{requestId}");
        return null;
    }

    // ----- Approvers -----

    public async Task<List<LeaveRequestRow>> GetRequestsAsync(RequestStatus? status)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var scope = await ApproverScope.ResolveAsync(_session, db);
        if (scope is null || !_session.Can(Permissions.LeaveApprove))
            return new List<LeaveRequestRow>();

        var (all, departments) = scope.Value;

        IQueryable<LeaveRequest> query = db.LeaveRequests.AsNoTracking()
            .Include(r => r.Employee).ThenInclude(e => e!.Department)
            .Include(r => r.LeaveType);

        if (!all)
            query = query.Where(r => r.Employee!.DepartmentId != null && departments.Contains(r.Employee.DepartmentId.Value));

        if (status is RequestStatus wanted)
            query = query.Where(r => r.Status == wanted);

        List<LeaveRequest> rows = await query.OrderByDescending(r => r.RequestedAt).Take(500).ToListAsync();
        return rows.Select(ToRow).ToList();
    }

    public async Task<string?> DecideAsync(int requestId, bool approve, string note)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var scope = await ApproverScope.ResolveAsync(_session, db);
        if (scope is null || !_session.Can(Permissions.LeaveApprove))
            return "You do not have permission to decide leave requests.";

        var (all, departments) = scope.Value;

        LeaveRequest? request = await db.LeaveRequests
            .Include(r => r.Employee)
            .Include(r => r.LeaveType)
            .FirstOrDefaultAsync(r => r.Id == requestId);

        if (request is null) return "Request not found.";
        if (request.EmployeeId == _session.EmployeeId) return "You cannot decide your own request.";

        if (!all && (request.Employee?.DepartmentId is not int department || !departments.Contains(department)))
            return "This request is outside your departments.";

        if (request.Status != RequestStatus.Pending) return "This request was already decided.";

        request.Status = approve ? RequestStatus.Approved : RequestStatus.Rejected;
        request.DecidedAt = DateTime.UtcNow;
        request.DecidedBy = _session.Username;
        request.DecisionNote = SelfServiceRules.Cut(note, 300);

        await db.SaveChangesAsync();
        await _audit.LogAsync(approve ? "leave.approved" : "leave.rejected",
            $"{request.Employee?.Lastname}, {request.Employee?.Firstname}",
            $"{request.LeaveType?.Name}: {request.StartDate:yyyy-MM-dd} to {request.EndDate:yyyy-MM-dd}.");
        return null;
    }

    // ----- HR -----

    public async Task<List<PersonOption>> GetEmployeeOptionsAsync()
    {
        if (!await AllowedAsync(Permissions.LeaveManage))
            return new List<PersonOption>();

        await using var db = await _factory.CreateDbContextAsync();

        return await db.Employees.AsNoTracking()
            .Where(e => e.IsActive)
            .OrderBy(e => e.Lastname).ThenBy(e => e.Firstname)
            .Select(e => new PersonOption(e.Id, e.Lastname + ", " + e.Firstname))
            .ToListAsync();
    }

    public async Task<List<LeaveBalanceRow>> GetBalancesForAsync(int employeeId, int year)
    {
        if (!await AllowedAsync(Permissions.LeaveManage))
            return new List<LeaveBalanceRow>();

        await using var db = await _factory.CreateDbContextAsync();

        if (!await db.Employees.AnyAsync(e => e.Id == employeeId))
            return new List<LeaveBalanceRow>();

        return await BuildBalancesAsync(db, employeeId, year);
    }

    public async Task<string?> SetEntitlementAsync(int employeeId, int leaveTypeId, int year, decimal days)
    {
        if (!await AllowedAsync(Permissions.LeaveManage))
            return "You do not have permission to change leave balances.";

        if (days < 0 || days > 365) return "Days must be between 0 and 365.";
        if (year < 2000 || year > 2100) return "Invalid year.";

        await using var db = await _factory.CreateDbContextAsync();

        if (!await db.Employees.AnyAsync(e => e.Id == employeeId) || !await db.LeaveTypes.AnyAsync(t => t.Id == leaveTypeId))
            return "Employee or leave type not found.";

        LeaveBalance? balance = await db.LeaveBalances
            .FirstOrDefaultAsync(b => b.EmployeeId == employeeId && b.LeaveTypeId == leaveTypeId && b.Year == year);

        if (balance is null)
            db.LeaveBalances.Add(new LeaveBalance { EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year, Entitlement = days });
        else
            balance.Entitlement = days;

        await db.SaveChangesAsync();
        await _audit.LogAsync("leave.entitlement", $"EMP-{employeeId:D4}", $"Type #{leaveTypeId}, {year}: {days:0.#} day(s).");
        return null;
    }

    public async Task<string?> SaveTypeAsync(LeaveType type)
    {
        if (!await AllowedAsync(Permissions.LeaveManage))
            return "You do not have permission to manage leave types.";

        string name = (type.Name ?? "").Trim();
        if (name.Length == 0 || name.Length > 60) return "Enter a name (60 characters at most).";
        if (type.DefaultDays < 0 || type.DefaultDays > 365) return "Default days must be between 0 and 365.";

        await using var db = await _factory.CreateDbContextAsync();

        string lowered = name.ToLower();
        bool duplicate = await db.LeaveTypes.AnyAsync(t => t.Name.ToLower() == lowered && t.Id != type.Id);
        if (duplicate) return "A leave type with that name already exists.";

        if (type.Id == 0)
        {
            db.LeaveTypes.Add(new LeaveType { Name = name, DefaultDays = type.DefaultDays, IsPaid = type.IsPaid, IsActive = type.IsActive });
        }
        else
        {
            LeaveType? existing = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == type.Id);
            if (existing is null) return "Leave type not found.";

            existing.Name = name;
            existing.DefaultDays = type.DefaultDays;
            existing.IsPaid = type.IsPaid;
            existing.IsActive = type.IsActive;
        }

        await db.SaveChangesAsync();
        await _audit.LogAsync("leave.type.saved", name);
        return null;
    }
}

// ============================================== Attendance corrections ==============================================

public sealed record CorrectionRow(int Id, string EmployeeName, string Department, DateTime Date, AttendanceStatus Status,
    TimeSpan? TimeIn, TimeSpan? TimeOut, string Reason, RequestStatus State, DateTime RequestedAt, string DecidedBy, string DecisionNote);

public interface ICorrectionService
{
    Task<List<CorrectionRow>> GetMineAsync();
    Task<string?> RequestAsync(DateTime date, AttendanceStatus status, TimeSpan? timeIn, TimeSpan? timeOut, string reason);
    Task<string?> CancelMineAsync(int id);
    Task<List<CorrectionRow>> GetForReviewAsync(RequestStatus? status);
    Task<string?> DecideAsync(int id, bool approve, string note);
}

public sealed class CorrectionService : ICorrectionService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public CorrectionService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
    }

    private async Task<bool> AllowedAsync(string permission)
    {
        await _session.EnsureAsync();
        return _session.Can(permission);
    }

    private static CorrectionRow ToRow(AttendanceCorrection c) => new(
        c.Id,
        c.Employee is null ? "" : $"{c.Employee.Lastname}, {c.Employee.Firstname}",
        c.Employee?.Department?.Name ?? "",
        c.Date, c.RequestedStatus, c.RequestedTimeIn, c.RequestedTimeOut, c.Reason, c.Status, c.RequestedAt, c.DecidedBy, c.DecisionNote);

    private static Task<bool> IsFinalizedAsync(ApplicationDbContext db, DateTime date) =>
        db.PayrollRuns.AnyAsync(r => r.Status == PayrollStatus.Finalized && r.PeriodStart <= date && r.PeriodEnd >= date);

    public async Task<List<CorrectionRow>> GetMineAsync()
    {
        if (!await AllowedAsync(Permissions.MyCorrections) || _session.EmployeeId is not int id)
            return new List<CorrectionRow>();

        await using var db = await _factory.CreateDbContextAsync();

        List<AttendanceCorrection> rows = await db.AttendanceCorrections.AsNoTracking()
            .Where(c => c.EmployeeId == id)
            .OrderByDescending(c => c.RequestedAt)
            .Take(200)
            .ToListAsync();

        return rows.Select(ToRow).ToList();
    }

    public async Task<string?> RequestAsync(DateTime date, AttendanceStatus status, TimeSpan? timeIn, TimeSpan? timeOut, string reason)
    {
        if (!await AllowedAsync(Permissions.MyCorrections) || _session.EmployeeId is not int id)
            return "Corrections are not available for your account.";

        date = date.Date;
        string text = (reason ?? "").Trim();

        if (date > DateTime.Today) return "You cannot correct a date in the future.";
        if (date < DateTime.Today.AddDays(-31)) return "Corrections can only be requested for the last 31 days. Please contact HR.";
        if (text.Length == 0) return "Please explain what needs to be corrected.";
        if (text.Length > 300) return "The reason is too long (300 characters at most).";
        if (timeIn.HasValue && timeOut.HasValue && timeOut <= timeIn) return "Time out must be later than time in.";

        await using var db = await _factory.CreateDbContextAsync();

        Employee? employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null || !employee.IsActive) return "Your employee record is not active.";

        if (await IsFinalizedAsync(db, date))
            return "That date is already in a finalized payroll. Please contact HR.";

        bool pending = await db.AttendanceCorrections.AnyAsync(c =>
            c.EmployeeId == id && c.Date == date && c.Status == RequestStatus.Pending);

        if (pending) return "You already have a pending correction for that date.";

        db.AttendanceCorrections.Add(new AttendanceCorrection
        {
            EmployeeId = id,
            Date = date,
            RequestedStatus = status,
            RequestedTimeIn = timeIn,
            RequestedTimeOut = timeOut,
            Reason = text
        });

        await db.SaveChangesAsync();
        await _audit.LogAsync("correction.requested", $"EMP-{id:D4}", $"{date:yyyy-MM-dd}");
        return null;
    }

    public async Task<string?> CancelMineAsync(int correctionId)
    {
        if (!await AllowedAsync(Permissions.MyCorrections) || _session.EmployeeId is not int id)
            return "Corrections are not available for your account.";

        await using var db = await _factory.CreateDbContextAsync();

        AttendanceCorrection? item = await db.AttendanceCorrections.FirstOrDefaultAsync(c => c.Id == correctionId && c.EmployeeId == id);
        if (item is null) return "Request not found.";
        if (item.Status != RequestStatus.Pending) return "Only pending requests can be cancelled.";

        item.Status = RequestStatus.Cancelled;
        item.DecidedAt = DateTime.UtcNow;
        item.DecidedBy = _session.Username;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<List<CorrectionRow>> GetForReviewAsync(RequestStatus? status)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var scope = await ApproverScope.ResolveAsync(_session, db);
        if (scope is null || !_session.Can(Permissions.CorrectionsReview))
            return new List<CorrectionRow>();

        var (all, departments) = scope.Value;

        IQueryable<AttendanceCorrection> query = db.AttendanceCorrections.AsNoTracking()
            .Include(c => c.Employee).ThenInclude(e => e!.Department);

        if (!all)
            query = query.Where(c => c.Employee!.DepartmentId != null && departments.Contains(c.Employee.DepartmentId.Value));

        if (status is RequestStatus wanted)
            query = query.Where(c => c.Status == wanted);

        List<AttendanceCorrection> rows = await query.OrderByDescending(c => c.RequestedAt).Take(500).ToListAsync();
        return rows.Select(ToRow).ToList();
    }

    public async Task<string?> DecideAsync(int correctionId, bool approve, string note)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var scope = await ApproverScope.ResolveAsync(_session, db);
        if (scope is null || !_session.Can(Permissions.CorrectionsReview))
            return "You do not have permission to review corrections.";

        var (all, departments) = scope.Value;

        AttendanceCorrection? item = await db.AttendanceCorrections
            .Include(c => c.Employee)
            .FirstOrDefaultAsync(c => c.Id == correctionId);

        if (item is null) return "Request not found.";
        if (item.EmployeeId == _session.EmployeeId) return "You cannot decide your own request.";

        if (!all && (item.Employee?.DepartmentId is not int department || !departments.Contains(department)))
            return "This request is outside your departments.";

        if (item.Status != RequestStatus.Pending) return "This request was already decided.";

        if (approve)
        {
            if (await IsFinalizedAsync(db, item.Date))
                return "That date is in a finalized payroll run. Reopen the payroll run before approving.";

            AttendanceRecord? record = await db.AttendanceRecords
                .FirstOrDefaultAsync(a => a.EmployeeId == item.EmployeeId && a.Date == item.Date);

            if (record is null)
            {
                record = new AttendanceRecord { EmployeeId = item.EmployeeId, Date = item.Date };
                db.AttendanceRecords.Add(record);
            }

            record.Status = item.RequestedStatus;
            record.TimeIn = item.RequestedTimeIn;
            record.TimeOut = item.RequestedTimeOut;
            record.Remarks = SelfServiceRules.Cut($"Corrected (request #{item.Id}): {item.Reason}", 250);
        }

        item.Status = approve ? RequestStatus.Approved : RequestStatus.Rejected;
        item.DecidedAt = DateTime.UtcNow;
        item.DecidedBy = _session.Username;
        item.DecisionNote = SelfServiceRules.Cut(note, 300);

        await db.SaveChangesAsync();
        await _audit.LogAsync(approve ? "correction.approved" : "correction.rejected",
            $"{item.Employee?.Lastname}, {item.Employee?.Firstname}", $"{item.Date:yyyy-MM-dd}");
        return null;
    }
}

// ================================================== Documents ==================================================

public sealed record DocumentRow(int Id, string Title, string Description, string FileName, long Size,
    DateTime UploadedAt, string UploadedBy, string Audience, bool IsActive);

public static class DocumentRules
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] Pdf = { 0x25, 0x50, 0x44, 0x46 };
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47 };
    private static readonly byte[] Jpg = { 0xFF, 0xD8, 0xFF };
    private static readonly byte[] Zip = { 0x50, 0x4B, 0x03, 0x04 };
    private static readonly byte[] Ole = { 0xD0, 0xCF, 0x11, 0xE0 };

    private static readonly Dictionary<string, (string Type, byte[] Signature)> Allowed =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = ("application/pdf", Pdf),
            [".png"] = ("image/png", Png),
            [".jpg"] = ("image/jpeg", Jpg),
            [".jpeg"] = ("image/jpeg", Jpg),
            [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Zip),
            [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Zip),
            [".doc"] = ("application/msword", Ole),
            [".xls"] = ("application/vnd.ms-excel", Ole)
        };

    // The type comes from the file's own first bytes, never from what the browser says.
    public static string? Validate(string fileName, byte[] data, out string contentType)
    {
        contentType = "";

        if (data.Length == 0) return "The file is empty.";
        if (data.Length > MaxBytes) return "The file must be 5 MB or smaller.";

        string extension = Path.GetExtension(fileName ?? "");

        if (!Allowed.TryGetValue(extension, out var rule))
            return "Allowed files: PDF, Word, Excel, PNG and JPG.";

        if (!data.AsSpan().StartsWith(rule.Signature))
            return "The file content does not match its type.";

        contentType = rule.Type;
        return null;
    }

    public static string SafeName(string fileName)
    {
        string name = Path.GetFileName(fileName ?? "file");

        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');

        name = name.Replace("\"", "_");
        return name.Length > 120 ? name[^120..] : name;
    }
}

public interface IDocumentService
{
    Task<List<DocumentRow>> GetMineAsync();
    Task<List<DocumentRow>> GetAllAsync();
    Task<List<PersonOption>> GetEmployeeOptionsAsync();
    Task<string?> UploadAsync(string title, string description, string fileName, byte[] data, int? employeeId);
    Task<string?> SetActiveAsync(int id, bool active);
    Task<string?> DeleteAsync(int id);
}

public sealed class DocumentService : IDocumentService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public DocumentService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
    }

    private async Task<bool> AllowedAsync(string permission)
    {
        await _session.EnsureAsync();
        return _session.Can(permission);
    }

    // The file contents are never loaded here, only the details.
    private static IQueryable<DocumentRow> Project(IQueryable<CompanyDocument> query) =>
        query.OrderByDescending(d => d.UploadedAt).Select(d => new DocumentRow(
            d.Id, d.Title, d.Description, d.FileName, d.SizeBytes, d.UploadedAt, d.UploadedBy,
            d.EmployeeId == null ? "Everyone" : d.Employee!.Lastname + ", " + d.Employee.Firstname,
            d.IsActive));

    public async Task<List<DocumentRow>> GetMineAsync()
    {
        if (!await AllowedAsync(Permissions.MyDocuments))
            return new List<DocumentRow>();

        int? mine = _session.EmployeeId;

        await using var db = await _factory.CreateDbContextAsync();

        return await Project(db.CompanyDocuments.AsNoTracking()
            .Where(d => d.IsActive && (d.EmployeeId == null || d.EmployeeId == mine))).ToListAsync();
    }

    public async Task<List<DocumentRow>> GetAllAsync()
    {
        if (!await AllowedAsync(Permissions.DocumentsManage))
            return new List<DocumentRow>();

        await using var db = await _factory.CreateDbContextAsync();
        return await Project(db.CompanyDocuments.AsNoTracking()).ToListAsync();
    }

    public async Task<List<PersonOption>> GetEmployeeOptionsAsync()
    {
        if (!await AllowedAsync(Permissions.DocumentsManage))
            return new List<PersonOption>();

        await using var db = await _factory.CreateDbContextAsync();

        return await db.Employees.AsNoTracking()
            .Where(e => e.IsActive)
            .OrderBy(e => e.Lastname).ThenBy(e => e.Firstname)
            .Select(e => new PersonOption(e.Id, e.Lastname + ", " + e.Firstname))
            .ToListAsync();
    }

    public async Task<string?> UploadAsync(string title, string description, string fileName, byte[] data, int? employeeId)
    {
        if (!await AllowedAsync(Permissions.DocumentsManage))
            return "You do not have permission to upload documents.";

        string cleanTitle = (title ?? "").Trim();
        if (cleanTitle.Length == 0 || cleanTitle.Length > 150) return "Enter a title (150 characters at most).";

        string? problem = DocumentRules.Validate(fileName, data, out string contentType);
        if (problem is not null) return problem;

        await using var db = await _factory.CreateDbContextAsync();

        if (employeeId is int id && !await db.Employees.AnyAsync(e => e.Id == id))
            return "The selected employee was not found.";

        string safeName = DocumentRules.SafeName(fileName);

        db.CompanyDocuments.Add(new CompanyDocument
        {
            Title = cleanTitle,
            Description = SelfServiceRules.Cut(description, 300),
            FileName = safeName,
            ContentType = contentType,
            SizeBytes = data.Length,
            Data = data,
            EmployeeId = employeeId,
            UploadedBy = _session.Username
        });

        await db.SaveChangesAsync();
        await _audit.LogAsync("document.uploaded", cleanTitle, safeName);
        return null;
    }

    public async Task<string?> SetActiveAsync(int id, bool active)
    {
        if (!await AllowedAsync(Permissions.DocumentsManage))
            return "You do not have permission to change documents.";

        await using var db = await _factory.CreateDbContextAsync();

        CompanyDocument? document = await db.CompanyDocuments.FirstOrDefaultAsync(d => d.Id == id);
        if (document is null) return "Document not found.";

        document.IsActive = active;
        await db.SaveChangesAsync();
        await _audit.LogAsync(active ? "document.shown" : "document.hidden", document.Title);
        return null;
    }

    public async Task<string?> DeleteAsync(int id)
    {
        if (!await AllowedAsync(Permissions.DocumentsManage))
            return "You do not have permission to delete documents.";

        await using var db = await _factory.CreateDbContextAsync();

        CompanyDocument? document = await db.CompanyDocuments.FirstOrDefaultAsync(d => d.Id == id);
        if (document is null) return null;

        string title = document.Title;
        db.CompanyDocuments.Remove(document);
        await db.SaveChangesAsync();
        await _audit.LogAsync("document.deleted", title);
        return null;
    }
}