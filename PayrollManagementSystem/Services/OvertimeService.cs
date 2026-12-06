using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

public sealed record OvertimeRow(int Id, string EmployeeName, string Department, DateTime Date, decimal Hours,
    string Reason, RequestStatus Status, DateTime RequestedAt, string DecidedBy, string DecisionNote, decimal Amount);

public interface IOvertimeService
{
    Task<List<OvertimeRow>> GetMineAsync();
    Task<string?> RequestAsync(DateTime date, decimal hours, string reason);
    Task<string?> CancelMineAsync(int id);
    Task<List<OvertimeRow>> GetForReviewAsync(RequestStatus? status);
    Task<string?> DecideAsync(int id, bool approve, string note);
}

public sealed class OvertimeService : IOvertimeService
{
    private const string PayItemName = "Overtime pay";

    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;

    public OvertimeService(IDbContextFactory<ApplicationDbContext> factory, UserSession session, IAuditService audit)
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

    private static OvertimeRow ToRow(OvertimeRequest o) => new(
        o.Id,
        o.Employee is null ? "" : $"{o.Employee.Lastname}, {o.Employee.Firstname}",
        o.Employee?.Department?.Name ?? "",
        o.Date, o.Hours, o.Reason, o.Status, o.RequestedAt, o.DecidedBy, o.DecisionNote, o.Amount);

    private static Task<bool> IsFinalizedAsync(ApplicationDbContext db, DateTime date) =>
        db.PayrollRuns.AnyAsync(r => r.Status == PayrollStatus.Finalized && r.PeriodStart <= date && r.PeriodEnd >= date);

    public async Task<List<OvertimeRow>> GetMineAsync()
    {
        if (!await AllowedAsync(Permissions.MyOvertime) || _session.EmployeeId is not int id)
            return new List<OvertimeRow>();

        await using var db = await _factory.CreateDbContextAsync();

        List<OvertimeRequest> rows = await db.OvertimeRequests.AsNoTracking()
            .Where(o => o.EmployeeId == id)
            .OrderByDescending(o => o.RequestedAt)
            .Take(200)
            .ToListAsync();

        return rows.Select(ToRow).ToList();
    }

    public async Task<string?> RequestAsync(DateTime date, decimal hours, string reason)
    {
        if (!await AllowedAsync(Permissions.MyOvertime) || _session.EmployeeId is not int id)
            return "Overtime requests are not available for your account.";

        date = date.Date;
        string text = (reason ?? "").Trim();

        if (hours < 0.5m || hours > 12m || hours * 2 != decimal.Floor(hours * 2))
            return "Enter the hours in steps of half an hour, from 0.5 to 12.";
        if (date < DateTime.Today.AddDays(-31)) return "Overtime can only be filed for the last 31 days. Please contact HR.";
        if (date > DateTime.Today.AddDays(14)) return "That date is too far ahead.";
        if (text.Length == 0) return "Please give a short reason.";
        if (text.Length > 300) return "The reason is too long (300 characters at most).";

        await using var db = await _factory.CreateDbContextAsync();

        Employee? employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null || !employee.IsActive) return "Your employee record is not active.";

        if (await IsFinalizedAsync(db, date))
            return "That date is already in a finalized payroll. Please contact HR.";

        bool duplicate = await db.OvertimeRequests.AnyAsync(o =>
            o.EmployeeId == id && o.Date == date
            && (o.Status == RequestStatus.Pending || o.Status == RequestStatus.Approved));

        if (duplicate) return "You already have an overtime request for that date.";

        db.OvertimeRequests.Add(new OvertimeRequest { EmployeeId = id, Date = date, Hours = hours, Reason = text });
        await db.SaveChangesAsync();

        await _audit.LogAsync("overtime.requested", $"EMP-{id:D4}", $"{date:yyyy-MM-dd}, {hours:0.#} hour(s).");
        return null;
    }

    public async Task<string?> CancelMineAsync(int requestId)
    {
        if (!await AllowedAsync(Permissions.MyOvertime) || _session.EmployeeId is not int id)
            return "Overtime requests are not available for your account.";

        await using var db = await _factory.CreateDbContextAsync();

        OvertimeRequest? item = await db.OvertimeRequests.FirstOrDefaultAsync(o => o.Id == requestId && o.EmployeeId == id);
        if (item is null) return "Request not found.";
        if (item.Status != RequestStatus.Pending) return "Only pending requests can be cancelled.";

        item.Status = RequestStatus.Cancelled;
        item.DecidedAt = DateTime.UtcNow;
        item.DecidedBy = _session.Username;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<List<OvertimeRow>> GetForReviewAsync(RequestStatus? status)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var scope = await ApproverScope.ResolveAsync(_session, db);
        if (scope is null || !_session.Can(Permissions.OvertimeApprove))
            return new List<OvertimeRow>();

        var (all, departments) = scope.Value;

        IQueryable<OvertimeRequest> query = db.OvertimeRequests.AsNoTracking()
            .Include(o => o.Employee).ThenInclude(e => e!.Department);

        if (!all)
            query = query.Where(o => o.Employee!.DepartmentId != null && departments.Contains(o.Employee.DepartmentId.Value));

        if (status is RequestStatus wanted)
            query = query.Where(o => o.Status == wanted);

        List<OvertimeRequest> rows = await query.OrderByDescending(o => o.RequestedAt).Take(500).ToListAsync();
        return rows.Select(ToRow).ToList();
    }

    public async Task<string?> DecideAsync(int requestId, bool approve, string note)
    {
        string who = "";
        string action;

        await using (var db = await _factory.CreateDbContextAsync())
        {
            var scope = await ApproverScope.ResolveAsync(_session, db);
            if (scope is null || !_session.Can(Permissions.OvertimeApprove))
                return "You do not have permission to decide overtime requests.";

            var (all, departments) = scope.Value;

            // Writes are serialized, so approving cannot collide with a payroll being finalized.
            await using var tx = await DbLock.BeginWriteAsync(db);

            OvertimeRequest? item = await db.OvertimeRequests
                .Include(o => o.Employee)
                .FirstOrDefaultAsync(o => o.Id == requestId);

            if (item is null) return "Request not found.";
            if (item.EmployeeId == _session.EmployeeId) return "You cannot decide your own request.";

            if (!all && (item.Employee?.DepartmentId is not int department || !departments.Contains(department)))
                return "This request is outside your departments.";

            if (item.Status != RequestStatus.Pending) return "This request was already decided.";

            if (approve)
            {
                if (await IsFinalizedAsync(db, item.Date))
                    return "That date is in a finalized payroll run. Reopen the payroll run before approving.";

                PayrollSettings settings = await db.PayrollSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync()
                                           ?? new PayrollSettings();

                SalaryHistory? history = await db.SalaryHistories.AsNoTracking()
                    .Where(h => h.EmployeeId == item.EmployeeId && h.EffectiveDate <= item.Date)
                    .OrderByDescending(h => h.EffectiveDate)
                    .FirstOrDefaultAsync();

                PayType payType = history?.PayType ?? item.Employee!.PayType;
                decimal rate = history?.Rate ?? item.Employee!.BasicSalary;

                decimal hourly = RateConverter.ToHourlyRate(payType, rate, settings);
                decimal amount = Math.Round(hourly * item.Hours * settings.OvertimeMultiplier, 2, MidpointRounding.AwayFromZero);

                if (amount <= 0)
                    return "The overtime amount works out to zero. Check the employee's pay rate.";

                PayItemType? type = await db.PayItemTypes.FirstOrDefaultAsync(t => t.Name.ToLower() == PayItemName.ToLower());

                if (type is null)
                {
                    type = new PayItemType { Name = PayItemName, Kind = PayItemKind.Earning, IsTaxable = true, CountsToward13thMonth = false, IsActive = true };
                    db.PayItemTypes.Add(type);
                }
                else if (type.Kind != PayItemKind.Earning)
                {
                    return $"A pay item named \"{PayItemName}\" exists but is not an earning. Rename it first.";
                }
                else if (!type.IsActive)
                {
                    type.IsActive = true;
                }

                await db.SaveChangesAsync();

                var payItem = new EmployeePayItem
                {
                    EmployeeId = item.EmployeeId,
                    PayItemTypeId = type.Id,
                    Amount = amount,
                    Schedule = PayItemSchedule.OneTime,
                    StartDate = item.Date,
                    Remarks = $"Overtime request #{item.Id}: {item.Hours:0.#} hour(s)"
                };

                db.EmployeePayItems.Add(payItem);
                await db.SaveChangesAsync();

                item.PayItemId = payItem.Id;
                item.Amount = amount;
            }

            item.Status = approve ? RequestStatus.Approved : RequestStatus.Rejected;
            item.DecidedAt = DateTime.UtcNow;
            item.DecidedBy = _session.Username;
            item.DecisionNote = SelfServiceRules.Cut(note, 300);

            await db.SaveChangesAsync();
            await tx.CommitAsync();

            who = $"{item.Employee?.Lastname}, {item.Employee?.Firstname}";
            action = approve ? "overtime.approved" : "overtime.rejected";
        }

        // Logged after the lock is released, so the audit write never waits on this change.
        await _audit.LogAsync(action, who, $"Request #{requestId}");
        return null;
    }
}