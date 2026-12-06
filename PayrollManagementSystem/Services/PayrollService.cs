using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class PayrollService : IPayrollService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public PayrollService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    // ===== Reading =====

    public async Task<List<PayrollRun>> GetRunsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.PayrollRuns
            .AsNoTracking()
            .Include(r => r.Payslips)
            .OrderByDescending(r => r.PeriodStart)
            .ToListAsync();
    }

    public async Task<List<PayrollRun>> GetFinalizedRunsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.PayrollRuns
            .AsNoTracking()
            .Where(r => r.Status == PayrollStatus.Finalized)
            .OrderByDescending(r => r.PeriodStart)
            .ToListAsync();
    }

    public async Task<PayrollRun?> GetRunAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);
    }

    public async Task<List<Payslip>> GetPayslipsAsync(int runId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Payslips
            .AsNoTracking()
            .Include(p => p.Lines)
            .Where(p => p.PayrollRunId == runId)
            .OrderBy(p => p.EmployeeName)
            .ToListAsync();
    }

    public async Task<Payslip?> GetPayslipAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Payslips
            .AsNoTracking()
            .Include(p => p.Lines)
            .Include(p => p.PayrollRun)
            .FirstOrDefaultAsync(p => p.Id == id);
    }

    // ===== Creating, finalizing, reopening, deleting =====

    /*  // Returns null when done, or an error message.
    public async Task<string?> CreateRunAsync(DateTime periodDate, DateTime payDate)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var settings = await db.PayrollSettings.AsNoTracking().FirstOrDefaultAsync()
                       ?? new PayrollSettings();

        PayPeriod period = PayPeriodHelper.GetPeriod(settings.PayFrequency, periodDate);

        var existingRuns = await db.PayrollRuns.AsNoTracking().ToListAsync();
        bool overlaps = existingRuns.Any(r => r.PeriodStart <= period.End && r.PeriodEnd >= period.Start);

        if (overlaps)
            return "A payroll run already covers some of those dates.";

        var run = new PayrollRun
        {
            PeriodStart = period.Start,
            PeriodEnd = period.End,
            PayDate = payDate.Date,
            Frequency = settings.PayFrequency
        };

        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();

        return await ComputeAsync(run.Id);
    }
    */

    public async Task<string?> CreateRunAsync(DateTime periodDate, DateTime payDate)
    {
        int runId;

        await using (var db = await _factory.CreateDbContextAsync())
        {
            await using var tx = await DbLock.BeginWriteAsync(db);

            var settings = await db.PayrollSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync()
                           ?? new PayrollSettings();

            PayPeriod period = PayPeriodHelper.GetPeriod(settings.PayFrequency, periodDate);

            var existingRuns = await db.PayrollRuns.AsNoTracking().ToListAsync();
            bool overlaps = existingRuns.Any(r => r.PeriodStart <= period.End && r.PeriodEnd >= period.Start);

            if (overlaps)
                return "A payroll run already covers some of those dates.";

            var run = new PayrollRun
            {
                PeriodStart = period.Start,
                PeriodEnd = period.End,
                PayDate = payDate.Date,
                Frequency = settings.PayFrequency
            };

            db.PayrollRuns.Add(run);
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            runId = run.Id;
        }

        return await ComputeAsync(runId);
    }

    public async Task<string?> ComputeAsync(int runId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await DbLock.BeginWriteAsync(db);

        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId);
        if (run is null)
            return "Payroll run not found.";

        if (run.Status != PayrollStatus.Draft)
            return "Only draft payroll runs can be recomputed.";

        var settings = await db.PayrollSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync()
                       ?? new PayrollSettings();

        var activeEmployees = await db.Employees.AsNoTracking()
            .Include(e => e.Department)
            .Where(e => e.IsActive)
            .ToListAsync();

        var employees = activeEmployees
            .Where(e => e.DateHired.Date <= run.PeriodEnd)
            .OrderBy(e => e.Lastname)
            .ThenBy(e => e.Firstname)
            .ToList();

        var ids = employees.Select(e => e.Id).ToList();

        var histories = await db.SalaryHistories.AsNoTracking()
            .Where(h => ids.Contains(h.EmployeeId))
            .ToListAsync();

        var attendance = await db.AttendanceRecords.AsNoTracking()
            .Where(a => a.Date >= run.PeriodStart && a.Date <= run.PeriodEnd)
            .ToListAsync();

        var payItems = await db.EmployeePayItems.AsNoTracking()
            .Include(p => p.PayItemType)
            .Where(p => ids.Contains(p.EmployeeId))
            .ToListAsync();

        var payslips = new List<Payslip>();

        foreach (var emp in employees)
        {
            payslips.Add(BuildPayslip(
                run,
                emp,
                settings,
                histories.Where(h => h.EmployeeId == emp.Id).ToList(),
                attendance.Where(a => a.EmployeeId == emp.Id).ToList(),
                payItems.Where(p => p.EmployeeId == emp.Id).ToList()));
        }

        var old = await db.Payslips
            .Include(p => p.Lines)
            .Where(p => p.PayrollRunId == runId)
            .ToListAsync();

        db.Payslips.RemoveRange(old);
        await db.SaveChangesAsync();

        db.Payslips.AddRange(payslips);
        run.ComputedAt = DateTime.Now;
        await db.SaveChangesAsync();

        await tx.CommitAsync();
        return null;
    }

    public async Task<string?> FinalizeAsync(int runId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await DbLock.BeginWriteAsync(db);

        var run = await db.PayrollRuns
            .Include(r => r.Payslips)
            .FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            return "Payroll run not found.";

        if (run.Status != PayrollStatus.Draft)
            return "This payroll run is already finalized.";

        if (run.Payslips.Count == 0)
            return "There are no payslips to finalize.";

        var negative = run.Payslips
            .Where(p => p.NetPay < 0)
            .Select(p => p.EmployeeName)
            .ToList();

        if (negative.Count > 0)
        {
            string names = string.Join("; ", negative.Take(3));
            string more = negative.Count > 3 ? " and others" : "";
            return $"Cannot finalize: negative net pay for {names}{more}. Review their deductions, then recompute.";
        }

        run.Status = PayrollStatus.Finalized;
        run.FinalizedAt = DateTime.Now;

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    public async Task<string?> ReopenAsync(int runId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await DbLock.BeginWriteAsync(db);

        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            return "Payroll run not found.";

        if (run.Status != PayrollStatus.Finalized)
            return "Only finalized payroll runs can be reopened.";

        if (run.PaidAt.HasValue)
            return "This payroll run is marked as paid. Mark it as unpaid before reopening it.";

        run.Status = PayrollStatus.Draft;
        run.FinalizedAt = null;

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    public async Task<string?> DeleteRunAsync(int runId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await DbLock.BeginWriteAsync(db);

        var run = await db.PayrollRuns
            .Include(r => r.Payslips)
            .ThenInclude(p => p.Lines)
            .FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            return null;

        if (run.Status != PayrollStatus.Draft)
            return "Finalized payroll runs cannot be deleted. Reopen the run first.";

        db.PayrollRuns.Remove(run);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    public async Task<string?> MarkPaidAsync(int runId, DateTime paidOn, string method, string reference)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await DbLock.BeginWriteAsync(db);

        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            return "Payroll run not found.";

        if (run.Status != PayrollStatus.Finalized)
            return "Only a finalized payroll run can be marked as paid.";

        if (run.PaidAt.HasValue)
            return "This payroll run is already marked as paid.";

        if (paidOn.Date < run.PeriodStart.Date)
            return "The payment date cannot be before the pay period starts.";

        run.PaidAt = paidOn.Date;
        run.PaymentMethod = (method ?? "").Trim();
        run.PaymentReference = (reference ?? "").Trim();

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    public async Task<string?> MarkUnpaidAsync(int runId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await DbLock.BeginWriteAsync(db);

        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            return "Payroll run not found.";

        if (!run.PaidAt.HasValue)
            return "This payroll run is not marked as paid.";

        run.PaidAt = null;
        run.PaymentMethod = "";
        run.PaymentReference = "";

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    // Light counts for the notification bell in the app bar.
    public async Task<PayrollAttention> GetAttentionAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();

        int drafts = await db.PayrollRuns.CountAsync(r => r.Status == PayrollStatus.Draft);
        int unpaid = await db.PayrollRuns.CountAsync(r => r.Status == PayrollStatus.Finalized && r.PaidAt == null);

        return new PayrollAttention(drafts, unpaid);
    }

    

    private static Payslip BuildPayslip(
        PayrollRun run,
        Employee emp,
        PayrollSettings s,
        List<SalaryHistory> history,
        List<AttendanceRecord> attendance,
        List<EmployeePayItem> payItems)
    {
        int periodsPerYear = PayPeriodHelper.PeriodsPerYear(run.Frequency);
        var period = new PayPeriod(run.PeriodStart, run.PeriodEnd);

        // The rate in force on the last day of the period decides the pay type and the basic pay.
        RateInfo endRate = RateOn(history, emp, run.PeriodEnd);
        bool isDaily = endRate.PayType == PayType.Daily;

        // Ignore any attendance dated before the employee was hired.
        var records = attendance.Where(a => a.Date >= emp.DateHired.Date).ToList();

        decimal basicPay = 0m;
        decimal absenceDeduction = 0m;
        decimal lateDeduction = 0m;

        if (isDaily)
        {
            // Daily-paid: paid for the days worked.
            foreach (var a in records)
            {
                decimal daily = DailyOn(history, emp, s, a.Date);

                if (a.Status == AttendanceStatus.HalfDay)
                    basicPay += daily / 2;
                else if (a.Status != AttendanceStatus.Absent)
                    basicPay += daily;
            }
        }
        else
        {
            // Monthly-paid: full pay for the period, minus absences.
            decimal perPeriod = endRate.Rate * 12 / periodsPerYear;
            basicPay = perPeriod * EmployedFraction(emp, run);

            foreach (var a in records)
            {
                decimal daily = DailyOn(history, emp, s, a.Date);

                if (a.Status == AttendanceStatus.Absent)
                    absenceDeduction += daily;
                else if (a.Status == AttendanceStatus.HalfDay)
                    absenceDeduction += daily / 2;
            }
        }

        // Lates apply to both pay types.
        foreach (var a in records)
        {
            decimal minutes = LateMinutes(a, s);
            if (minutes <= 0)
                continue;

            decimal hourly = DailyOn(history, emp, s, a.Date) / s.HoursPerDay;
            lateDeduction += minutes * hourly / 60;
        }

        basicPay = Round2(basicPay);
        absenceDeduction = Round2(absenceDeduction);
        lateDeduction = Round2(lateDeduction);

        // ----- Earnings and pay-item deductions -----
        var lines = new List<PayslipLine>
        {
            new PayslipLine
            {
                Kind = PayItemKind.Earning,
                Code = PayslipCodes.Basic,
                Description = "Basic pay",
                Amount = basicPay,
                IsTaxable = true,
                CountsToward13thMonth = true
            }
        };

        var itemDeductions = new List<PayslipLine>();
        decimal taxableOtherEarnings = 0m;

        foreach (var item in payItems)
        {
            var type = item.PayItemType;
            if (type is null || !type.IsActive)
                continue;

            decimal amount = Round2(ItemAmountForPeriod(item, run, periodsPerYear));
            if (amount <= 0)
                continue;

            if (type.Kind == PayItemKind.Earning)
            {
                lines.Add(new PayslipLine
                {
                    Kind = PayItemKind.Earning,
                    Code = PayslipCodes.Earning,
                    Description = type.Name,
                    Amount = amount,
                    IsTaxable = type.IsTaxable,
                    CountsToward13thMonth = type.CountsToward13thMonth
                });

                if (type.IsTaxable)
                    taxableOtherEarnings += amount;
            }
            else
            {
                itemDeductions.Add(new PayslipLine
                {
                    Kind = PayItemKind.Deduction,
                    Code = PayslipCodes.Deduction,
                    Description = type.Name,
                    Amount = amount
                });
            }
        }

        // ----- Contributions -----
        decimal monthlyBasis = RateConverter.ToMonthlyEquivalent(endRate.PayType, endRate.Rate, s);
        ContributionResult c = ContributionCalculator.Compute(monthlyBasis);
        decimal share = ContributionShare(run.Frequency, s.ContributionSchedule, period);

        decimal sss = Round2(c.SssEmployee * share);
        decimal phic = Round2(c.PhilHealthEmployee * share);
        decimal hdmf = Round2(c.PagIbigEmployee * share);

        // ----- Withholding tax -----
        decimal taxableIncome = basicPay - absenceDeduction - lateDeduction
                                + taxableOtherEarnings - sss - phic - hdmf;
        decimal tax = ContributionCalculator.ComputeWithholdingTax(taxableIncome, periodsPerYear);

        // ----- Deduction lines, in the order they appear on a payslip -----
        AddDeduction(lines, PayslipCodes.Absent, "Absences", absenceDeduction);
        AddDeduction(lines, PayslipCodes.Late, "Late / tardiness", lateDeduction);
        AddDeduction(lines, PayslipCodes.Sss, "SSS", sss);
        AddDeduction(lines, PayslipCodes.PhilHealth, "PhilHealth", phic);
        AddDeduction(lines, PayslipCodes.PagIbig, "Pag-IBIG", hdmf);
        AddDeduction(lines, PayslipCodes.Tax, "Withholding tax", tax);
        lines.AddRange(itemDeductions);

        decimal gross = lines.Where(l => l.Kind == PayItemKind.Earning).Sum(l => l.Amount);
        decimal totalDeductions = lines.Where(l => l.Kind == PayItemKind.Deduction).Sum(l => l.Amount);

        return new Payslip
        {
            PayrollRunId = run.Id,
            EmployeeId = emp.Id,
            EmployeeName = $"{emp.Lastname}, {emp.Firstname}",
            Position = emp.Position,
            Department = emp.Department?.Name ?? "",
            PayType = endRate.PayType,
            Rate = endRate.Rate,
            BasicPay = basicPay,
            BasicEarned = basicPay - absenceDeduction - lateDeduction,
            GrossPay = gross,
            TaxableIncome = Math.Max(taxableIncome, 0m),
            TotalDeductions = totalDeductions,
            NetPay = gross - totalDeductions,
            EmployerSss = Round2(c.SssEmployer * share),
            EmployerPhilHealth = Round2(c.PhilHealthEmployer * share),
            EmployerPagIbig = Round2(c.PagIbigEmployer * share),
            Lines = lines
        };
    }

    // ===== Small helpers =====

    private static void AddDeduction(List<PayslipLine> lines, string code, string description, decimal amount)
    {
        if (amount <= 0)
            return;

        lines.Add(new PayslipLine
        {
            Kind = PayItemKind.Deduction,
            Code = code,
            Description = description,
            Amount = amount
        });
    }

    // The newest rate that took effect on or before the date.
    private static RateInfo RateOn(List<SalaryHistory> history, Employee emp, DateTime date)
    {
        var row = history
            .Where(h => h.EffectiveDate <= date.Date)
            .OrderByDescending(h => h.EffectiveDate)
            .FirstOrDefault();

        return row is null
            ? new RateInfo(emp.PayType, emp.BasicSalary)
            : new RateInfo(row.PayType, row.Rate);
    }

    private static decimal DailyOn(List<SalaryHistory> history, Employee emp, PayrollSettings s, DateTime date)
    {
        RateInfo r = RateOn(history, emp, date);
        return RateConverter.ToDailyRate(r.PayType, r.Rate, s);
    }

    // Share of the period the employee was employed (calendar days). 1 = the whole period.
    private static decimal EmployedFraction(Employee emp, PayrollRun run)
    {
        DateTime start = emp.DateHired.Date > run.PeriodStart ? emp.DateHired.Date : run.PeriodStart;

        decimal totalDays = (run.PeriodEnd - run.PeriodStart).Days + 1;
        decimal employedDays = (run.PeriodEnd - start).Days + 1;

        return Math.Clamp(employedDays / totalDays, 0m, 1m);
    }

    // Whole minutes late, or 0 when within the grace period.
    private static decimal LateMinutes(AttendanceRecord a, PayrollSettings s)
    {
        if (a.Status != AttendanceStatus.Present && a.Status != AttendanceStatus.Late)
            return 0m;

        if (a.TimeIn is not { } timeIn)
            return 0m;

        double minutesLate = (timeIn - s.WorkStartTime).TotalMinutes;

        if (minutesLate <= s.LateGraceMinutes)
            return 0m;

        return (decimal)Math.Round(minutesLate);
    }

    private static decimal ItemAmountForPeriod(EmployeePayItem item, PayrollRun run, int periodsPerYear)
    {
        DateTime start = item.StartDate.Date;

        if (item.Schedule == PayItemSchedule.OneTime)
            return start >= run.PeriodStart && start <= run.PeriodEnd ? item.Amount : 0m;

        bool started = start <= run.PeriodEnd;
        bool notEnded = item.EndDate is null || item.EndDate.Value.Date >= run.PeriodStart;

        if (!started || !notEnded)
            return 0m;

        return item.Schedule == PayItemSchedule.MonthlySplit
            ? item.Amount * 12 / periodsPerYear
            : item.Amount;
    }

    // What share of the monthly contribution is taken in this payroll.
    private static decimal ContributionShare(PayFrequency frequency, ContributionSchedule schedule, PayPeriod period)
    {
        if (frequency == PayFrequency.Monthly)
            return 1m;

        if (frequency == PayFrequency.Weekly)
            return 12m / 52m;

        bool firstHalf = PayPeriodHelper.IsFirstHalf(period);

        return schedule switch
        {
            ContributionSchedule.FirstPayrollOfMonth => firstHalf ? 1m : 0m,
            ContributionSchedule.LastPayrollOfMonth => firstHalf ? 0m : 1m,
            _ => 0.5m
        };
    }

    private static decimal Round2(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}