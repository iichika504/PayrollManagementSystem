using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class SalaryHistoryService : ISalaryHistoryService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public SalaryHistoryService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<List<SalaryHistory>> GetByEmployeeAsync(int employeeId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.SalaryHistories
            .AsNoTracking()
            .Where(h => h.EmployeeId == employeeId)
            .OrderByDescending(h => h.EffectiveDate)
            .ToListAsync();
    }

    // Returns null when saved, or an error message.
    public async Task<string?> ChangeSalaryAsync(int employeeId, PayType payType, decimal rate,
                                                 DateTime effectiveDate, string reason)
    {
        if (rate <= 0)
            return "Rate must be greater than zero.";

        effectiveDate = effectiveDate.Date;

        await using var db = await _factory.CreateDbContextAsync();

        var employee = await db.Employees.FindAsync(employeeId);
        if (employee is null)
            return "Employee not found.";

        if (effectiveDate < employee.DateHired.Date)
            return "Effective date cannot be before the hire date.";

        var rows = await db.SalaryHistories
            .Where(h => h.EmployeeId == employeeId)
            .ToListAsync();

        // Employees created before salary history existed: record their current rate first.
        if (rows.Count == 0)
        {
            var baseline = new SalaryHistory
            {
                EmployeeId = employeeId,
                PayType = employee.PayType,
                Rate = employee.BasicSalary,
                EffectiveDate = employee.DateHired.Date,
                Reason = "Initial rate"
            };
            db.SalaryHistories.Add(baseline);
            rows.Add(baseline);
        }

        if (rows.Any(h => h.EffectiveDate == effectiveDate))
            return "A rate change with that effective date already exists.";

        var change = new SalaryHistory
        {
            EmployeeId = employeeId,
            PayType = payType,
            Rate = rate,
            EffectiveDate = effectiveDate,
            Reason = (reason ?? "").Trim()
        };
        db.SalaryHistories.Add(change);
        rows.Add(change);

        // Keep the employee's "current rate" in step with the history.
        var current = rows
            .Where(h => h.EffectiveDate <= DateTime.Today)
            .OrderByDescending(h => h.EffectiveDate)
            .FirstOrDefault();

        if (current is not null)
        {
            employee.PayType = current.PayType;
            employee.BasicSalary = current.Rate;
        }

        await db.SaveChangesAsync();
        return null;
    }

    // "What was this employee's rate on this date?" Payroll will use this.
    public async Task<RateInfo?> GetRateAsOfAsync(int employeeId, DateTime date)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var row = await db.SalaryHistories
            .AsNoTracking()
            .Where(h => h.EmployeeId == employeeId && h.EffectiveDate <= date.Date)
            .OrderByDescending(h => h.EffectiveDate)
            .FirstOrDefaultAsync();

        if (row is not null)
            return new RateInfo(row.PayType, row.Rate);

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId);

        return employee is null ? null : new RateInfo(employee.PayType, employee.BasicSalary);
    }

    // Makes each employee's "current rate" match the history as of today.
    // Needed when a raise was recorded with a future effective date and that date has now arrived.
    public async Task SyncCurrentRatesAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();

        DateTime today = DateTime.Today;

        var histories = await db.SalaryHistories
            .Where(h => h.EffectiveDate <= today)
            .ToListAsync();

        var employees = await db.Employees.ToListAsync();

        foreach (var emp in employees)
        {
            var current = histories
                .Where(h => h.EmployeeId == emp.Id)
                .OrderByDescending(h => h.EffectiveDate)
                .FirstOrDefault();

            if (current is null)
                continue;

            if (emp.PayType != current.PayType || emp.BasicSalary != current.Rate)
            {
                emp.PayType = current.PayType;
                emp.BasicSalary = current.Rate;
            }
        }

        await db.SaveChangesAsync();
    }
}