namespace PayrollManagementSystem.DTOs;

public enum ReportType
{
    PayrollSummary,
    PayrollRegister,
    Deductions,
    Earnings,
    EmployeeHistory,
    DepartmentSummary,
    GovernmentContributions,
    Attendance
}

public enum EmploymentStatusFilter
{
    All,
    Active,
    Inactive
}

public enum PaymentStatusFilter
{
    All,
    Paid,
    Unpaid
}

public enum ReportColumnType
{
    Text,
    Money,
    Number,
    Date,
    Percent
}

public record ReportColumn(string Header, ReportColumnType Type = ReportColumnType.Text);

public record ReportKpi(string Label, string Value, string? Caption = null);

public class ReportFilter
{
    public const string NoDepartment = "(No department)";

    // A single finalized payroll run. When set, From and To are ignored.
    public int? RunId { get; set; }

    // Runs whose period END date is inside this range are included.
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }

    public int? EmployeeId { get; set; }

    // Department name as stored on the payslip, or NoDepartment.
    public string? Department { get; set; }

    public EmploymentStatusFilter Status { get; set; } = EmploymentStatusFilter.All;
    public PaymentStatusFilter Payment { get; set; } = PaymentStatusFilter.All;

    // Earnings report only.
    public bool IncludeBasicPay { get; set; }

    public ReportFilter Clone() => (ReportFilter)MemberwiseClone();
}

public class ReportResult
{
    public ReportType Type { get; set; }
    public string CompanyName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public DateTime GeneratedAt { get; set; } = DateTime.Now;

    // Set when the report cannot run yet (for example, a required filter is missing).
    public string? ValidationMessage { get; set; }

    public List<ReportColumn> Columns { get; set; } = new();

    // Each row has one value per column: string, decimal, int, DateTime or null.
    public List<object?[]> Rows { get; set; } = new();

    // One value per column, or null when the report has no totals.
    public object?[]? Totals { get; set; }

    public List<ReportKpi> Kpis { get; set; } = new();
    public List<string> Notes { get; set; } = new();
}