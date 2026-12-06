using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.DTOs;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class ReportService : IReportService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Deduction codes that have their own report column. Anything else is "other".
    private static readonly string[] KnownDeductionCodes =
    {
        PayslipCodes.Absent, PayslipCodes.Late, PayslipCodes.Sss,
        PayslipCodes.PhilHealth, PayslipCodes.PagIbig, PayslipCodes.Tax
    };

    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public ReportService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    // ===== Entry point =====

    public async Task<ReportResult> GenerateAsync(ReportType type, ReportFilter filter)
    {
        filter ??= new ReportFilter();

        ReportResult result = type switch
        {
            ReportType.PayrollSummary => await BuildSummaryAsync(filter),
            ReportType.PayrollRegister => await BuildRegisterAsync(filter),
            ReportType.Deductions => await BuildDeductionsAsync(filter),
            ReportType.Earnings => await BuildEarningsAsync(filter),
            ReportType.EmployeeHistory => await BuildHistoryAsync(filter),
            ReportType.DepartmentSummary => await BuildDepartmentAsync(filter),
            ReportType.GovernmentContributions => await BuildGovernmentAsync(filter),
            ReportType.Attendance => await BuildAttendanceAsync(filter),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown report type.")
        };

        result.Type = type;
        result.CompanyName = await GetCompanyNameAsync();
        EnsureShape(result);
        return result;
    }

    // ===== Shared data =====

    // One flattened payslip. All payroll reports are built from these rows,
    // so their totals always reconcile.
    private sealed class SlipRow
    {
        public int PayslipId { get; init; }
        public int RunId { get; init; }
        public int EmployeeId { get; init; }
        public string EmployeeName { get; init; } = "";
        public string Position { get; init; } = "";
        public string Department { get; init; } = "";
        public DateTime PeriodStart { get; init; }
        public DateTime PeriodEnd { get; init; }
        public PayType PayType { get; init; }
        public decimal Rate { get; init; }

        public decimal BasicPay { get; init; }
        public decimal OtherEarnings { get; init; }
        public decimal Gross { get; init; }

        public decimal Absences { get; init; }
        public decimal Lates { get; init; }
        public decimal Sss { get; init; }
        public decimal PhilHealth { get; init; }
        public decimal PagIbig { get; init; }
        public decimal Tax { get; init; }
        public decimal OtherDeductions { get; init; }
        public decimal TotalDeductions { get; init; }

        public decimal Net { get; init; }
        public decimal TaxableIncome { get; init; }

        public decimal EmployerSss { get; init; }
        public decimal EmployerPhilHealth { get; init; }
        public decimal EmployerPagIbig { get; init; }

        public bool IsConsistent { get; init; }
        public bool IsPaid { get; init; }
        public DateTime? PaidAt { get; init; }
        public List<PayslipLine> Lines { get; init; } = new();

        public string DepartmentLabel =>
            string.IsNullOrWhiteSpace(Department) ? ReportFilter.NoDepartment : Department;

        public decimal GovernmentEmployee => Sss + PhilHealth + PagIbig;
        public decimal EmployerTotal => EmployerSss + EmployerPhilHealth + EmployerPagIbig;
    }

    private sealed record Loaded(List<PayrollRun> Runs, List<SlipRow> Slips, string? EmployeeName);

    private async Task<Loaded> LoadAsync(ReportFilter f)
    {
        await using var db = await _factory.CreateDbContextAsync();

        // 1. Finalized payroll runs only. Draft runs never appear in reports.
        IQueryable<PayrollRun> runQuery = db.PayrollRuns
            .AsNoTracking()
            .Where(r => r.Status == PayrollStatus.Finalized);

        if (f.RunId is int runId)
        {
            runQuery = runQuery.Where(r => r.Id == runId);
        }
        else
        {
            if (f.From is DateTime fromValue)
            {
                DateTime fromDate = fromValue.Date;
                runQuery = runQuery.Where(r => r.PeriodEnd >= fromDate);
            }

            if (f.To is DateTime toValue)
            {
                DateTime toDate = toValue.Date;
                runQuery = runQuery.Where(r => r.PeriodEnd <= toDate);
            }
        }

        if (f.Payment == PaymentStatusFilter.Paid)
            runQuery = runQuery.Where(r => r.PaidAt != null);
        else if (f.Payment == PaymentStatusFilter.Unpaid)
            runQuery = runQuery.Where(r => r.PaidAt == null);

        List<PayrollRun> runs = await runQuery.OrderBy(r => r.PeriodStart).ToListAsync();

        string? employeeName = null;
        if (f.EmployeeId is int nameId)
        {
            employeeName = await db.Employees
                .AsNoTracking()
                .Where(e => e.Id == nameId)
                .Select(e => e.Lastname + ", " + e.Firstname)
                .FirstOrDefaultAsync();
        }

        if (runs.Count == 0)
            return new Loaded(runs, new List<SlipRow>(), employeeName);

        // 2. Payslips of those runs, filtered in the database.
        List<int> runIds = runs.Select(r => r.Id).ToList();

        IQueryable<Payslip> slipQuery = db.Payslips
            .AsNoTracking()
            .Include(p => p.Lines)
            .Where(p => runIds.Contains(p.PayrollRunId));

        if (f.EmployeeId is int employeeId)
            slipQuery = slipQuery.Where(p => p.EmployeeId == employeeId);



        if (!string.IsNullOrWhiteSpace(f.Department))
        {
            string department = f.Department == ReportFilter.NoDepartment ? "" : f.Department;
            slipQuery = slipQuery.Where(p => p.Department == department);
        }

        if (f.Status != EmploymentStatusFilter.All)
        {
            bool wantActive = f.Status == EmploymentStatusFilter.Active;
            slipQuery = slipQuery.Where(p => p.Employee!.IsActive == wantActive);
        }

        List<Payslip> payslips = await slipQuery.ToListAsync();

        // 3. Flatten in memory. Money is summed here because SQLite cannot
        //    aggregate decimal columns reliably.
        Dictionary<int, PayrollRun> runById = runs.ToDictionary(r => r.Id);

        List<SlipRow> slips = payslips
            .Select(p => ToRow(p, runById[p.PayrollRunId]))
            .OrderBy(s => s.PeriodStart)
            .ThenBy(s => s.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new Loaded(runs, slips, employeeName);
    }

    private static SlipRow ToRow(Payslip p, PayrollRun run)
    {
        decimal LineTotal(string code) =>
            p.Lines.Where(l => l.Code == code).Sum(l => l.Amount);

        decimal earningLines = p.Lines
            .Where(l => l.Kind == PayItemKind.Earning)
            .Sum(l => l.Amount);

        decimal deductionLines = p.Lines
            .Where(l => l.Kind == PayItemKind.Deduction)
            .Sum(l => l.Amount);

        decimal otherDeductions = p.Lines
            .Where(l => l.Kind == PayItemKind.Deduction && !KnownDeductionCodes.Contains(l.Code))
            .Sum(l => l.Amount);

        bool consistent =
            Math.Abs(earningLines - p.GrossPay) < 0.01m
            && Math.Abs(deductionLines - p.TotalDeductions) < 0.01m
            && Math.Abs(p.GrossPay - p.TotalDeductions - p.NetPay) < 0.01m;

        return new SlipRow
        {
            PayslipId = p.Id,
            RunId = p.PayrollRunId,
            EmployeeId = p.EmployeeId,
            EmployeeName = p.EmployeeName,
            Position = p.Position,
            Department = p.Department,
            PeriodStart = run.PeriodStart,
            PeriodEnd = run.PeriodEnd,
            PayType = p.PayType,
            Rate = p.Rate,
            BasicPay = p.BasicPay,
            OtherEarnings = LineTotal(PayslipCodes.Earning),
            Gross = p.GrossPay,
            Absences = LineTotal(PayslipCodes.Absent),
            Lates = LineTotal(PayslipCodes.Late),
            Sss = LineTotal(PayslipCodes.Sss),
            PhilHealth = LineTotal(PayslipCodes.PhilHealth),
            PagIbig = LineTotal(PayslipCodes.PagIbig),
            Tax = LineTotal(PayslipCodes.Tax),
            OtherDeductions = otherDeductions,
            TotalDeductions = p.TotalDeductions,
            Net = p.NetPay,
            TaxableIncome = p.TaxableIncome,
            EmployerSss = p.EmployerSss,
            EmployerPhilHealth = p.EmployerPhilHealth,
            EmployerPagIbig = p.EmployerPagIbig,
            IsConsistent = consistent,
            IsPaid = run.PaidAt.HasValue,
            PaidAt = run.PaidAt,
            Lines = p.Lines.OrderBy(l => l.Id).ToList()
        };
    }

    // ===== A. Payroll Summary =====

    private async Task<ReportResult> BuildSummaryAsync(ReportFilter f)
    {
        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Payroll Summary Report", f, data);

        r.Columns = new List<ReportColumn>
    {
        new("Payroll period"),
        new("Pay date", ReportColumnType.Date),
        new("Payment status"),
        new("Employees", ReportColumnType.Number),
        new("Basic pay", ReportColumnType.Money),
        new("Other earnings", ReportColumnType.Money),
        new("Gross pay", ReportColumnType.Money),
        new("Gov't contributions (employee)", ReportColumnType.Money),
        new("Withholding tax", ReportColumnType.Money),
        new("Attendance & other deductions", ReportColumnType.Money),
        new("Total deductions", ReportColumnType.Money),
        new("Net pay", ReportColumnType.Money),
        new("Employer contributions", ReportColumnType.Money)
    };

        foreach (PayrollRun run in data.Runs)
        {
            List<SlipRow> slips = data.Slips.Where(s => s.RunId == run.Id).ToList();
            if (slips.Count == 0)
                continue;

            r.Rows.Add(new object?[]
            {
            Label(run.PeriodStart, run.PeriodEnd),
            run.PayDate,
            run.PaidAt.HasValue
                ? "Paid " + run.PaidAt.Value.ToString("MMM dd, yyyy", Inv)
                : "Unpaid",
            slips.Select(s => s.EmployeeId).Distinct().Count(),
            slips.Sum(s => s.BasicPay),
            slips.Sum(s => s.OtherEarnings),
            slips.Sum(s => s.Gross),
            slips.Sum(s => s.GovernmentEmployee),
            slips.Sum(s => s.Tax),
            slips.Sum(s => s.Absences + s.Lates + s.OtherDeductions),
            slips.Sum(s => s.TotalDeductions),
            slips.Sum(s => s.Net),
            slips.Sum(s => s.EmployerTotal)
            });
        }

        int employees = data.Slips.Select(s => s.EmployeeId).Distinct().Count();
        decimal gross = data.Slips.Sum(s => s.Gross);
        decimal deductions = data.Slips.Sum(s => s.TotalDeductions);
        decimal net = data.Slips.Sum(s => s.Net);
        decimal employer = data.Slips.Sum(s => s.EmployerTotal);
        decimal paidNet = data.Slips.Where(s => s.IsPaid).Sum(s => s.Net);
        decimal unpaidNet = data.Slips.Where(s => !s.IsPaid).Sum(s => s.Net);

        if (r.Rows.Count > 0)
        {
            r.Totals = new object?[]
            {
            "TOTAL",
            null,
            null,
            employees,
            data.Slips.Sum(s => s.BasicPay),
            data.Slips.Sum(s => s.OtherEarnings),
            gross,
            data.Slips.Sum(s => s.GovernmentEmployee),
            data.Slips.Sum(s => s.Tax),
            data.Slips.Sum(s => s.Absences + s.Lates + s.OtherDeductions),
            deductions,
            net,
            employer
            };
        }

        r.Kpis.Add(new ReportKpi("Gross pay", Peso(gross)));
        r.Kpis.Add(new ReportKpi("Total deductions", Peso(deductions), "Employee deductions only"));
        r.Kpis.Add(new ReportKpi("Net pay", Peso(net)));
        r.Kpis.Add(new ReportKpi("Paid", Peso(paidNet), "Net pay of runs marked as paid"));
        r.Kpis.Add(new ReportKpi("Unpaid", Peso(unpaidNet), "Finalized, not yet marked as paid"));
        r.Kpis.Add(new ReportKpi("Allowances & other earnings", Peso(data.Slips.Sum(s => s.OtherEarnings)), "Excludes basic pay"));
        r.Kpis.Add(new ReportKpi("Employer contributions", Peso(employer), "Company cost, not deducted from pay"));
        r.Kpis.Add(new ReportKpi("Employees paid", employees.ToString(Inv), $"{data.Runs.Count} payroll run(s)"));

        r.Notes.Add("Paid and unpaid come from marking each payroll run as paid in Payroll. Individual employee payments are not tracked separately.");
        r.Notes.Add("The Employees figure in the total row counts distinct employees across all runs shown.");
        return r;
    }

    // ===== B. Payroll Register =====

    private async Task<ReportResult> BuildRegisterAsync(ReportFilter f)
    {
        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Payroll Register", f, data);

        r.Columns = new List<ReportColumn>
    {
        new("Employee ID"),
        new("Employee"),
        new("Department"),
        new("Position"),
        new("Payroll period"),
        new("Rate", ReportColumnType.Money),
        new("Pay basis"),
        new("Basic pay", ReportColumnType.Money),
        new("Other earnings", ReportColumnType.Money),
        new("Gross pay", ReportColumnType.Money),
        new("Absences & lates", ReportColumnType.Money),
        new("SSS", ReportColumnType.Money),
        new("PhilHealth", ReportColumnType.Money),
        new("Pag-IBIG", ReportColumnType.Money),
        new("Withholding tax", ReportColumnType.Money),
        new("Other deductions", ReportColumnType.Money),
        new("Total deductions", ReportColumnType.Money),
        new("Net pay", ReportColumnType.Money),
        new("Payment status")
    };

        foreach (SlipRow s in data.Slips)
        {
            r.Rows.Add(new object?[]
            {
            EmployeeNo(s.EmployeeId),
            s.EmployeeName,
            s.DepartmentLabel,
            s.Position,
            Label(s.PeriodStart, s.PeriodEnd),
            s.Rate,
            s.PayType == PayType.Daily ? "Daily" : "Monthly",
            s.BasicPay,
            s.OtherEarnings,
            s.Gross,
            s.Absences + s.Lates,
            s.Sss,
            s.PhilHealth,
            s.PagIbig,
            s.Tax,
            s.OtherDeductions,
            s.TotalDeductions,
            s.Net,
            s.IsPaid ? "Paid" : "Unpaid"
            });
        }

        decimal gross = data.Slips.Sum(s => s.Gross);
        decimal deductions = data.Slips.Sum(s => s.TotalDeductions);
        decimal net = data.Slips.Sum(s => s.Net);

        if (r.Rows.Count > 0)
        {
            r.Totals = new object?[]
            {
            "TOTAL",
            $"{data.Slips.Count} payslip(s)",
            null,
            null,
            null,
            null,
            null,
            data.Slips.Sum(s => s.BasicPay),
            data.Slips.Sum(s => s.OtherEarnings),
            gross,
            data.Slips.Sum(s => s.Absences + s.Lates),
            data.Slips.Sum(s => s.Sss),
            data.Slips.Sum(s => s.PhilHealth),
            data.Slips.Sum(s => s.PagIbig),
            data.Slips.Sum(s => s.Tax),
            data.Slips.Sum(s => s.OtherDeductions),
            deductions,
            net,
            null
            };
        }

        r.Kpis.Add(new ReportKpi("Payslips", data.Slips.Count.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Gross pay", Peso(gross)));
        r.Kpis.Add(new ReportKpi("Total deductions", Peso(deductions)));
        r.Kpis.Add(new ReportKpi("Net pay", Peso(net)));

        r.Notes.Add("Overtime pay, holiday pay and days/hours worked are not stored on payslips, so they are not shown. Employer contributions are not part of this register; see the Government Contributions report.");
        r.Notes.Add("Allowances, bonuses and other pay items appear together as \"Other earnings\".");
        return r;
    }

    // ===== D. Deductions =====

    private async Task<ReportResult> BuildDeductionsAsync(ReportFilter f)
    {
        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Deductions Report", f, data);

        r.Columns = new List<ReportColumn>
        {
            new("Employee"),
            new("Department"),
            new("Payroll period"),
            new("Category"),
            new("Deduction"),
            new("Amount", ReportColumnType.Money)
        };

        decimal total = 0m;
        var byCategory = new Dictionary<string, decimal>
        {
            ["Government contributions"] = 0m,
            ["Withholding tax"] = 0m,
            ["Attendance"] = 0m,
            ["Other deductions"] = 0m
        };

        foreach (SlipRow s in data.Slips)
        {
            foreach (PayslipLine line in s.Lines.Where(l => l.Kind == PayItemKind.Deduction))
            {
                string category = DeductionCategory(line.Code);

                r.Rows.Add(new object?[]
                {
                    s.EmployeeName,
                    s.DepartmentLabel,
                    Label(s.PeriodStart, s.PeriodEnd),
                    category,
                    line.Description,
                    line.Amount
                });

                total += line.Amount;
                byCategory[category] += line.Amount;
            }
        }

        if (r.Rows.Count > 0)
            r.Totals = new object?[] { "TOTAL", null, null, null, null, total };

        r.Kpis.Add(new ReportKpi("Total deductions", Peso(total)));
        foreach (KeyValuePair<string, decimal> item in byCategory)
            r.Kpis.Add(new ReportKpi(item.Key, Peso(item.Value)));

        r.Notes.Add("Employee deductions only. Employer contributions are not deducted from pay and are not listed here.");
        r.Notes.Add("The total equals \"Total deductions\" in the Payroll Register for the same filters.");
        return r;
    }

    // ===== E. Earnings and allowances =====

    private async Task<ReportResult> BuildEarningsAsync(ReportFilter f)
    {
        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Allowances and Earnings Report", f, data);

        r.Columns = new List<ReportColumn>
        {
            new("Employee"),
            new("Department"),
            new("Payroll period"),
            new("Earning"),
            new("Taxable"),
            new("Counts to 13th month"),
            new("Amount", ReportColumnType.Money)
        };

        decimal total = 0m;
        var employeeIds = new HashSet<int>();

        foreach (SlipRow s in data.Slips)
        {
            foreach (PayslipLine line in s.Lines.Where(l => l.Kind == PayItemKind.Earning))
            {
                if (!f.IncludeBasicPay && line.Code == PayslipCodes.Basic)
                    continue;

                r.Rows.Add(new object?[]
                {
                    s.EmployeeName,
                    s.DepartmentLabel,
                    Label(s.PeriodStart, s.PeriodEnd),
                    line.Description,
                    line.IsTaxable ? "Yes" : "No",
                    line.CountsToward13thMonth ? "Yes" : "No",
                    line.Amount
                });

                total += line.Amount;
                employeeIds.Add(s.EmployeeId);
            }
        }

        if (r.Rows.Count > 0)
            r.Totals = new object?[] { "TOTAL", null, null, null, null, null, total };

        r.Kpis.Add(new ReportKpi("Total listed", Peso(total)));
        r.Kpis.Add(new ReportKpi("Entries", r.Rows.Count.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Employees", employeeIds.Count.ToString(Inv)));

        r.Notes.Add(f.IncludeBasicPay
            ? "Basic pay is included in this list."
            : "Basic pay is excluded. Turn on \"Include basic pay\" to list it.");
        return r;
    }

    // ===== F. Employee payroll history =====

    // ===== F. Employee payroll history =====

    private async Task<ReportResult> BuildHistoryAsync(ReportFilter f)
    {
        if (f.EmployeeId is null)
            return Invalid("Employee Payroll History", "Select an employee to view their payroll history.");

        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Employee Payroll History", f, data);

        r.Columns = new List<ReportColumn>
    {
        new("Payroll period"),
        new("Pay date", ReportColumnType.Date),
        new("Basic pay", ReportColumnType.Money),
        new("Other earnings", ReportColumnType.Money),
        new("Gross pay", ReportColumnType.Money),
        new("Total deductions", ReportColumnType.Money),
        new("Net pay", ReportColumnType.Money),
        new("Net change vs previous", ReportColumnType.Money),
        new("Change %", ReportColumnType.Percent),
        new("Payment status")
    };

        Dictionary<int, PayrollRun> runById = data.Runs.ToDictionary(x => x.Id);
        decimal? previousNet = null;

        foreach (SlipRow s in data.Slips)
        {
            decimal? change = previousNet is null ? null : s.Net - previousNet.Value;
            decimal? percent = previousNet is null || previousNet.Value == 0m
                ? null
                : change / previousNet.Value;

            r.Rows.Add(new object?[]
            {
            Label(s.PeriodStart, s.PeriodEnd),
            runById[s.RunId].PayDate,
            s.BasicPay,
            s.OtherEarnings,
            s.Gross,
            s.TotalDeductions,
            s.Net,
            change,
            percent,
            s.IsPaid ? "Paid" : "Unpaid"
            });

            previousNet = s.Net;
        }

        decimal gross = data.Slips.Sum(s => s.Gross);
        decimal net = data.Slips.Sum(s => s.Net);

        if (r.Rows.Count > 0)
        {
            r.Totals = new object?[]
            {
            "TOTAL",
            null,
            data.Slips.Sum(s => s.BasicPay),
            data.Slips.Sum(s => s.OtherEarnings),
            gross,
            data.Slips.Sum(s => s.TotalDeductions),
            net,
            null,
            null,
            null
            };
        }

        r.Kpis.Add(new ReportKpi("Payroll periods", data.Slips.Count.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Total gross pay", Peso(gross)));
        r.Kpis.Add(new ReportKpi("Total net pay", Peso(net)));

        if (data.Slips.Count > 0)
        {
            r.Kpis.Add(new ReportKpi("Average net per period", Peso(Math.Round(net / data.Slips.Count, 2, MidpointRounding.AwayFromZero))));
            r.Kpis.Add(new ReportKpi("Latest net pay", Peso(data.Slips[^1].Net), Label(data.Slips[^1].PeriodStart, data.Slips[^1].PeriodEnd)));
        }

        r.Notes.Add("\"Net change vs previous\" compares each period with the one before it in this list.");
        return r;
    }

    // ===== G. Department summary =====

    private async Task<ReportResult> BuildDepartmentAsync(ReportFilter f)
    {
        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Department Payroll Summary", f, data);

        r.Columns = new List<ReportColumn>
        {
            new("Department"),
            new("Employees", ReportColumnType.Number),
            new("Basic pay", ReportColumnType.Money),
            new("Gross pay", ReportColumnType.Money),
            new("Total deductions", ReportColumnType.Money),
            new("Net pay", ReportColumnType.Money),
            new("Employer contributions", ReportColumnType.Money),
            new("Total payroll cost", ReportColumnType.Money),
            new("Share of cost", ReportColumnType.Percent)
        };

        var groups = data.Slips
            .GroupBy(s => s.DepartmentLabel)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        decimal totalCost = data.Slips.Sum(s => s.Gross + s.EmployerTotal);

        foreach (var g in groups)
        {
            decimal gross = g.Sum(s => s.Gross);
            decimal employer = g.Sum(s => s.EmployerTotal);
            decimal cost = gross + employer;

            r.Rows.Add(new object?[]
            {
                g.Key,
                g.Select(s => s.EmployeeId).Distinct().Count(),
                g.Sum(s => s.BasicPay),
                gross,
                g.Sum(s => s.TotalDeductions),
                g.Sum(s => s.Net),
                employer,
                cost,
                totalCost == 0m ? 0m : cost / totalCost
            });
        }

        if (r.Rows.Count > 0)
        {
            r.Totals = new object?[]
            {
                "TOTAL",
                data.Slips.Select(s => s.EmployeeId).Distinct().Count(),
                data.Slips.Sum(s => s.BasicPay),
                data.Slips.Sum(s => s.Gross),
                data.Slips.Sum(s => s.TotalDeductions),
                data.Slips.Sum(s => s.Net),
                data.Slips.Sum(s => s.EmployerTotal),
                totalCost,
                totalCost == 0m ? 0m : 1m
            };
        }

        r.Kpis.Add(new ReportKpi("Departments", groups.Count.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Total payroll cost", Peso(totalCost), "Gross pay + employer contributions"));

        var top = groups
            .OrderByDescending(g => g.Sum(s => s.Gross + s.EmployerTotal))
            .FirstOrDefault();

        if (top is not null)
            r.Kpis.Add(new ReportKpi("Highest-cost department", top.Key, Peso(top.Sum(s => s.Gross + s.EmployerTotal))));

        r.Notes.Add("Departments are taken from each payslip as it was when the payroll was computed, so history stays accurate if an employee moves.");
        r.Notes.Add("An employee who changed department appears in both; the total row counts each employee once.");
        return r;
    }

    // ===== H. Government contributions and tax =====

    private async Task<ReportResult> BuildGovernmentAsync(ReportFilter f)
    {
        Loaded data = await LoadAsync(f);
        ReportResult r = NewResult("Government Contributions and Tax Report", f, data);

        r.Columns = new List<ReportColumn>
        {
            new("Employee ID"),
            new("Employee"),
            new("Department"),
            new("SSS (employee)", ReportColumnType.Money),
            new("SSS (employer)", ReportColumnType.Money),
            new("SSS total", ReportColumnType.Money),
            new("PhilHealth (employee)", ReportColumnType.Money),
            new("PhilHealth (employer)", ReportColumnType.Money),
            new("PhilHealth total", ReportColumnType.Money),
            new("Pag-IBIG (employee)", ReportColumnType.Money),
            new("Pag-IBIG (employer)", ReportColumnType.Money),
            new("Pag-IBIG total", ReportColumnType.Money),
            new("Withholding tax", ReportColumnType.Money)
        };

        var employees = data.Slips
            .GroupBy(s => s.EmployeeId)
            .Select(g => new { Latest = g.OrderByDescending(x => x.PeriodEnd).First(), Items = g.ToList() })
            .OrderBy(x => x.Latest.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var e in employees)
        {
            decimal sssEe = e.Items.Sum(s => s.Sss);
            decimal sssEr = e.Items.Sum(s => s.EmployerSss);
            decimal phEe = e.Items.Sum(s => s.PhilHealth);
            decimal phEr = e.Items.Sum(s => s.EmployerPhilHealth);
            decimal hdEe = e.Items.Sum(s => s.PagIbig);
            decimal hdEr = e.Items.Sum(s => s.EmployerPagIbig);

            r.Rows.Add(new object?[]
            {
                EmployeeNo(e.Latest.EmployeeId),
                e.Latest.EmployeeName,
                e.Latest.DepartmentLabel,
                sssEe, sssEr, sssEe + sssEr,
                phEe, phEr, phEe + phEr,
                hdEe, hdEr, hdEe + hdEr,
                e.Items.Sum(s => s.Tax)
            });
        }

        decimal tSssEe = data.Slips.Sum(s => s.Sss);
        decimal tSssEr = data.Slips.Sum(s => s.EmployerSss);
        decimal tPhEe = data.Slips.Sum(s => s.PhilHealth);
        decimal tPhEr = data.Slips.Sum(s => s.EmployerPhilHealth);
        decimal tHdEe = data.Slips.Sum(s => s.PagIbig);
        decimal tHdEr = data.Slips.Sum(s => s.EmployerPagIbig);
        decimal tTax = data.Slips.Sum(s => s.Tax);

        if (r.Rows.Count > 0)
        {
            r.Totals = new object?[]
            {
                "TOTAL",
                $"{employees.Count} employee(s)",
                null,
                tSssEe, tSssEr, tSssEe + tSssEr,
                tPhEe, tPhEr, tPhEe + tPhEr,
                tHdEe, tHdEr, tHdEe + tHdEr,
                tTax
            };
        }

        decimal employeeShare = tSssEe + tPhEe + tHdEe;
        decimal employerShare = tSssEr + tPhEr + tHdEr;

        r.Kpis.Add(new ReportKpi("Employee deductions", Peso(employeeShare), "SSS + PhilHealth + Pag-IBIG"));
        r.Kpis.Add(new ReportKpi("Employer contributions", Peso(employerShare), "Not deducted from pay"));
        r.Kpis.Add(new ReportKpi("Contributions to remit", Peso(employeeShare + employerShare), "Employee + employer"));
        r.Kpis.Add(new ReportKpi("Withholding tax", Peso(tTax)));

        r.Notes.Add("Amounts are the values saved on each finalized payslip. Nothing is recalculated and no rates are assumed in this report.");
        r.Notes.Add("The SSS employer share includes the Employees' Compensation (EC) amount.");
        r.Notes.Add("SSS, PhilHealth, Pag-IBIG and TIN numbers are not stored in the system, so they are not shown. Confirm totals against the agency remittance records before paying.");
        return r;
    }

    // ===== I. Attendance =====

    private async Task<ReportResult> BuildAttendanceAsync(ReportFilter f)
    {
        const string title = "Attendance and Payroll Report";

        await using var db = await _factory.CreateDbContextAsync();

        PayrollRun? run = null;
        DateTime? startValue = null;
        DateTime? endValue = null;

        if (f.RunId is int runId)
        {
            run = await db.PayrollRuns
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == runId && x.Status == PayrollStatus.Finalized);

            if (run is null)
                return Invalid(title, "The selected payroll run was not found or is not finalized.");

            startValue = run.PeriodStart;
            endValue = run.PeriodEnd;
        }
        else if (f.From is DateTime a && f.To is DateTime b)
        {
            startValue = a.Date;
            endValue = b.Date;
        }

        if (startValue is null || endValue is null)
            return Invalid(title, "Choose a payroll period, or both a From and a To date.");

        if (endValue < startValue)
            return Invalid(title, "The To date cannot be before the From date.");

        DateTime start = startValue.Value;
        DateTime end = endValue.Value;

        IQueryable<AttendanceRecord> query = db.AttendanceRecords
            .AsNoTracking()
            .Include(x => x.Employee)
            .ThenInclude(e => e!.Department)
            .Where(x => x.Date >= start && x.Date <= end);

        if (f.EmployeeId is int employeeId)
            query = query.Where(x => x.EmployeeId == employeeId);

        if (f.Status != EmploymentStatusFilter.All)
        {
            bool wantActive = f.Status == EmploymentStatusFilter.Active;
            query = query.Where(x => x.Employee!.IsActive == wantActive);
        }

        if (!string.IsNullOrWhiteSpace(f.Department))
        {
            if (f.Department == ReportFilter.NoDepartment)
            {
                query = query.Where(x => x.Employee!.DepartmentId == null);
            }
            else
            {
                string department = f.Department;
                query = query.Where(x => x.Employee!.Department!.Name == department);
            }
        }

        List<AttendanceRecord> records = await query.ToListAsync();

        // Absence and late deductions come from the finalized payslips of the chosen run.
        bool withDeductions = run is not null;
        var deductions = new Dictionary<int, (decimal Absences, decimal Lates)>();

        if (withDeductions)
        {
            Loaded data = await LoadAsync(f);
            foreach (SlipRow s in data.Slips)
                deductions[s.EmployeeId] = (s.Absences, s.Lates);
        }

        var r = new ReportResult
        {
            Title = title,
            Subtitle = $"Attendance from {Label(start, end)}"
        };

        r.Columns = new List<ReportColumn>
        {
            new("Employee ID"),
            new("Employee"),
            new("Department"),
            new("Days recorded", ReportColumnType.Number),
            new("Present", ReportColumnType.Number),
            new("Late", ReportColumnType.Number),
            new("Half day", ReportColumnType.Number),
            new("Absent", ReportColumnType.Number),
            new("On leave", ReportColumnType.Number),
            new("Hours worked", ReportColumnType.Number)
        };

        if (withDeductions)
        {
            r.Columns.Add(new ReportColumn("Absence deduction", ReportColumnType.Money));
            r.Columns.Add(new ReportColumn("Late deduction", ReportColumnType.Money));
        }

        var groups = records
            .GroupBy(x => x.EmployeeId)
            .Select(g => new { Employee = g.First().Employee!, Items = g.ToList() })
            .OrderBy(x => x.Employee.Lastname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Employee.Firstname, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int totalDays = 0, totalPresent = 0, totalLate = 0, totalHalf = 0, totalAbsent = 0, totalLeave = 0;
        decimal totalHours = 0m, totalAbsenceDeduction = 0m, totalLateDeduction = 0m;

        foreach (var g in groups)
        {
            int present = g.Items.Count(x => x.Status == AttendanceStatus.Present);
            int late = g.Items.Count(x => x.Status == AttendanceStatus.Late);
            int half = g.Items.Count(x => x.Status == AttendanceStatus.HalfDay);
            int absent = g.Items.Count(x => x.Status == AttendanceStatus.Absent);
            int leave = g.Items.Count(x => x.Status == AttendanceStatus.OnLeave);
            decimal hours = Math.Round((decimal)g.Items.Sum(x => x.HoursWorked), 2, MidpointRounding.AwayFromZero);

            var row = new List<object?>
            {
                EmployeeNo(g.Employee.Id),
                $"{g.Employee.Lastname}, {g.Employee.Firstname}",
                g.Employee.Department?.Name ?? ReportFilter.NoDepartment,
                g.Items.Count, present, late, half, absent, leave, hours
            };

            if (withDeductions)
            {
                (decimal Absences, decimal Lates) d = deductions.TryGetValue(g.Employee.Id, out var found)
                    ? found
                    : (0m, 0m);

                row.Add(d.Absences);
                row.Add(d.Lates);
                totalAbsenceDeduction += d.Absences;
                totalLateDeduction += d.Lates;
            }

            r.Rows.Add(row.ToArray());

            totalDays += g.Items.Count;
            totalPresent += present;
            totalLate += late;
            totalHalf += half;
            totalAbsent += absent;
            totalLeave += leave;
            totalHours += hours;
        }

        if (r.Rows.Count > 0)
        {
            var totals = new List<object?>
            {
                "TOTAL", $"{groups.Count} employee(s)", null,
                totalDays, totalPresent, totalLate, totalHalf, totalAbsent, totalLeave, totalHours
            };

            if (withDeductions)
            {
                totals.Add(totalAbsenceDeduction);
                totals.Add(totalLateDeduction);
            }

            r.Totals = totals.ToArray();
        }

        r.Kpis.Add(new ReportKpi("Employees with records", groups.Count.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Absences", totalAbsent.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Late records", totalLate.ToString(Inv)));
        r.Kpis.Add(new ReportKpi("Hours worked", totalHours.ToString("N2", Inv)));

        if (withDeductions)
            r.Kpis.Add(new ReportKpi("Attendance deductions", Peso(totalAbsenceDeduction + totalLateDeduction), "From the finalized payslips"));

        r.Notes.Add("Overtime hours, undertime and overtime pay are not tracked in the system, so they are not reported.");
        r.Notes.Add("Only employees who have attendance records in the period appear. Departments shown are the employees' current departments.");
        r.Notes.Add(withDeductions
            ? "Deductions are taken from the finalized payslips of the selected payroll run."
            : "Select a payroll period to also show the absence and late deductions applied in payroll.");
        return r;
    }

    // ===== Helpers =====

    private static ReportResult NewResult(string title, ReportFilter f, Loaded data)
    {
        var result = new ReportResult
        {
            Title = title,
            Subtitle = Describe(f, data)
        };

        result.Notes.Add("Based on finalized payroll runs only. Draft runs are never included.");

        List<SlipRow> inconsistent = data.Slips.Where(s => !s.IsConsistent).ToList();
        if (inconsistent.Count > 0)
        {
            string names = string.Join("; ", inconsistent.Take(3).Select(s => s.EmployeeName));
            result.Notes.Add($"Data check: {inconsistent.Count} payslip(s) have line items that do not add up to the saved gross, deductions or net ({names}). Totals use the saved payslip amounts.");
        }

        return result;
    }

    private static ReportResult Invalid(string title, string message) =>
        new() { Title = title, ValidationMessage = message };

    private static string Describe(ReportFilter f, Loaded data)
    {
        var parts = new List<string>();

        if (data.Runs.Count == 0)
        {
            parts.Add("No finalized payroll run matches the selected period");
        }
        else if (data.Runs.Count == 1)
        {
            PayrollRun run = data.Runs[0];
            parts.Add($"Pay period: {Label(run.PeriodStart, run.PeriodEnd)} (pay date {run.PayDate.ToString("MMM dd, yyyy", Inv)})");
        }
        else
        {
            parts.Add($"{data.Runs.Count} payroll runs: {Label(data.Runs[0].PeriodStart, data.Runs[^1].PeriodEnd)}");
        }

        if (f.RunId is null && (f.From is not null || f.To is not null))
        {
            string from = f.From is DateTime a ? a.ToString("MMM dd, yyyy", Inv) : "start";
            string to = f.To is DateTime b ? b.ToString("MMM dd, yyyy", Inv) : "latest";
            parts.Add($"Runs ending {from} to {to}");
        }

        if (f.Payment != PaymentStatusFilter.All)
            parts.Add("Payment: " + f.Payment);

        if (!string.IsNullOrWhiteSpace(f.Department))
            parts.Add("Department: " + f.Department);

        if (data.EmployeeName is not null)
            parts.Add("Employee: " + data.EmployeeName);

        if (f.Status != EmploymentStatusFilter.All)
            parts.Add("Employment status: " + f.Status);

        return string.Join("  |  ", parts);
    }

    private static string DeductionCategory(string code) => code switch
    {
        PayslipCodes.Absent or PayslipCodes.Late => "Attendance",
        PayslipCodes.Sss or PayslipCodes.PhilHealth or PayslipCodes.PagIbig => "Government contributions",
        PayslipCodes.Tax => "Withholding tax",
        _ => "Other deductions"
    };

    private static string Label(DateTime start, DateTime end) =>
        $"{start.ToString("MMM dd", Inv)} to {end.ToString("MMM dd, yyyy", Inv)}";

    private static string EmployeeNo(int id) => $"EMP-{id:D4}";

    private static string Peso(decimal amount) =>
        ReportFormatter.Display(amount, ReportColumnType.Money);

    // Catches programming mistakes early: every row must have one value per column.
    private static void EnsureShape(ReportResult r)
    {
        int count = r.Columns.Count;

        foreach (object?[] row in r.Rows)
        {
            if (row.Length != count)
                throw new InvalidOperationException(
                    $"Report \"{r.Title}\" produced a row with {row.Length} values for {count} columns.");
        }

        if (r.Totals is not null && r.Totals.Length != count)
            throw new InvalidOperationException(
                $"Report \"{r.Title}\" produced a totals row with {r.Totals.Length} values for {count} columns.");
    }

    private async Task<string> GetCompanyNameAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();

        string? name = await db.PayrollSettings
            .AsNoTracking()
            .OrderBy(s => s.Id)
            .Select(s => s.CompanyName)
            .FirstOrDefaultAsync();

        return name ?? "";
    }
}