using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.DTOs;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Services;
using Xunit;

namespace PayrollManagementSystem.Tests;

public sealed class ReportServiceTests : IDisposable
{
    private sealed class TestFactory : IDbContextFactory<ApplicationDbContext>
    {
        private readonly DbContextOptions<ApplicationDbContext> _options;

        public TestFactory(SqliteConnection connection)
        {
            _options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(connection)
                .Options;
        }

        public ApplicationDbContext CreateDbContext() => new ApplicationDbContext(_options);
    }

    private readonly SqliteConnection _connection;
    private readonly TestFactory _factory;
    private readonly ReportService _service;

    private int _annId;
    private int _finalizedRunId;

    public ReportServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _factory = new TestFactory(_connection);

        using (var db = _factory.CreateDbContext())
            db.Database.EnsureCreated();

        Seed();
        _service = new ReportService(_factory);
    }

    public void Dispose() => _connection.Dispose();

    // Ann:  gross 13,000.00, deductions 1,537.50, net 11,462.50 (Zenica 1)
    // Ben:  gross 10,000.00, deductions   850.00, net  9,150.00 (Zenica 2)
    // Total gross 23,000.00 | deductions 2,387.50 | net 20,612.50
    // Employer contributions: 1,662.50 + 1,350.00 = 3,012.50 (not part of deductions)
    private void Seed()
    {
        using var db = _factory.CreateDbContext();

        var ann = new Employee { Firstname = "Ann", Lastname = "Alpha", Phonenumber = "1" };
        var ben = new Employee { Firstname = "Ben", Lastname = "Beta", Phonenumber = "2" };
        db.Employees.AddRange(ann, ben);
        db.SaveChanges();

        var finalized = new PayrollRun
        {
            PeriodStart = new DateTime(2026, 11, 1),
            PeriodEnd = new DateTime(2026, 11, 15),
            PayDate = new DateTime(2026, 11, 15),
            Frequency = PayFrequency.SemiMonthly,
            Status = PayrollStatus.Finalized
        };

        var draft = new PayrollRun
        {
            PeriodStart = new DateTime(2026, 11, 16),
            PeriodEnd = new DateTime(2026, 11, 30),
            PayDate = new DateTime(2026, 11, 30),
            Frequency = PayFrequency.SemiMonthly,
            Status = PayrollStatus.Draft
        };

        db.PayrollRuns.AddRange(finalized, draft);
        db.SaveChanges();

        db.Payslips.Add(Slip(finalized, ann, "Zenica 1", 12500m, 500m, 625m, 312.5m, 100m, 0m, 500m, 1250m, 312.5m, 100m));
        db.Payslips.Add(Slip(finalized, ben, "Zenica 2", 10000m, 0m, 500m, 250m, 100m, 0m, 0m, 1000m, 250m, 100m));

        // A draft payslip that must never appear in any report.
        db.Payslips.Add(Slip(draft, ann, "Zenica 1", 99999m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m));

        db.SaveChanges();

        _annId = ann.Id;
        _finalizedRunId = finalized.Id;
    }

    private static Payslip Slip(PayrollRun run, Employee emp, string department,
        decimal basic, decimal allowance, decimal sss, decimal phic, decimal hdmf,
        decimal tax, decimal loan, decimal erSss, decimal erPhic, decimal erHdmf)
    {
        var lines = new List<PayslipLine>
        {
            new() { Kind = PayItemKind.Earning, Code = PayslipCodes.Basic, Description = "Basic pay", Amount = basic },
            new() { Kind = PayItemKind.Earning, Code = PayslipCodes.Earning, Description = "Allowance", Amount = allowance },
            new() { Kind = PayItemKind.Deduction, Code = PayslipCodes.Sss, Description = "SSS", Amount = sss },
            new() { Kind = PayItemKind.Deduction, Code = PayslipCodes.PhilHealth, Description = "PhilHealth", Amount = phic },
            new() { Kind = PayItemKind.Deduction, Code = PayslipCodes.PagIbig, Description = "Pag-IBIG", Amount = hdmf },
            new() { Kind = PayItemKind.Deduction, Code = PayslipCodes.Tax, Description = "Withholding tax", Amount = tax },
            new() { Kind = PayItemKind.Deduction, Code = PayslipCodes.Deduction, Description = "Cash advance", Amount = loan }
        };

        decimal gross = basic + allowance;
        decimal deductions = sss + phic + hdmf + tax + loan;

        return new Payslip
        {
            PayrollRunId = run.Id,
            EmployeeId = emp.Id,
            EmployeeName = $"{emp.Lastname}, {emp.Firstname}",
            Position = "Staff",
            Department = department,
            PayType = PayType.Monthly,
            Rate = 25000m,
            BasicPay = basic,
            BasicEarned = basic,
            GrossPay = gross,
            TaxableIncome = gross,
            TotalDeductions = deductions,
            NetPay = gross - deductions,
            EmployerSss = erSss,
            EmployerPhilHealth = erPhic,
            EmployerPagIbig = erHdmf,
            Lines = lines
        };
    }

    private static decimal Total(ReportResult report, string header)
    {
        int index = report.Columns.FindIndex(c => c.Header == header);
        Assert.True(index >= 0, $"Column '{header}' not found.");
        Assert.NotNull(report.Totals);
        return Convert.ToDecimal(report.Totals![index]);
    }

    [Fact]
    public async Task Summary_And_Register_Totals_Reconcile()
    {
        var filter = new ReportFilter();
        var summary = await _service.GenerateAsync(ReportType.PayrollSummary, filter);
        var register = await _service.GenerateAsync(ReportType.PayrollRegister, filter);

        foreach (string header in new[] { "Gross pay", "Total deductions", "Net pay" })
            Assert.Equal(Total(summary, header), Total(register, header));

        Assert.Equal(23000m, Total(register, "Gross pay"));
        Assert.Equal(2387.5m, Total(register, "Total deductions"));
        Assert.Equal(20612.5m, Total(register, "Net pay"));
    }

    [Fact]
    public async Task Draft_Runs_Are_Excluded()
    {
        var register = await _service.GenerateAsync(ReportType.PayrollRegister, new ReportFilter());
        Assert.Equal(2, register.Rows.Count);
    }

    [Fact]
    public async Task Employer_Contributions_Are_Not_Counted_As_Deductions()
    {
        var summary = await _service.GenerateAsync(ReportType.PayrollSummary, new ReportFilter());

        Assert.Equal(2387.5m, Total(summary, "Total deductions"));
        Assert.Equal(3012.5m, Total(summary, "Employer contributions"));
    }

    [Fact]
    public async Task Deductions_Report_Total_Matches_Register()
    {
        var filter = new ReportFilter();
        var deductions = await _service.GenerateAsync(ReportType.Deductions, filter);
        var register = await _service.GenerateAsync(ReportType.PayrollRegister, filter);

        Assert.Equal(Total(register, "Total deductions"), Total(deductions, "Amount"));
    }

    [Fact]
    public async Task Department_Filter_Limits_Rows()
    {
        var filter = new ReportFilter { Department = "Zenica 1" };
        var register = await _service.GenerateAsync(ReportType.PayrollRegister, filter);

        Assert.Single(register.Rows);
        Assert.Equal(13000m, Total(register, "Gross pay"));
    }

    [Fact]
    public async Task Employee_History_Requires_An_Employee()
    {
        var result = await _service.GenerateAsync(ReportType.EmployeeHistory, new ReportFilter());
        Assert.NotNull(result.ValidationMessage);
    }

    [Fact]
    public async Task Every_Report_Returns_A_Consistent_Shape()
    {
        var filter = new ReportFilter { RunId = _finalizedRunId, EmployeeId = _annId };

        foreach (ReportType type in Enum.GetValues<ReportType>())
        {
            // GenerateAsync throws if any row or totals row has the wrong number of values.
            var result = await _service.GenerateAsync(type, filter);
            Assert.NotEmpty(result.Columns);
        }
    }
}