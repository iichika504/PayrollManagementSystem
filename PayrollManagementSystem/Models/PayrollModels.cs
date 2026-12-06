using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace PayrollManagementSystem.Models;

public class PayrollRun
{
    public int Id { get; set; }

    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public DateTime PayDate { get; set; }

    public PayFrequency Frequency { get; set; }

    public PayrollStatus Status { get; set; } = PayrollStatus.Draft;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? ComputedAt { get; set; }
    public DateTime? FinalizedAt { get; set; }

    // Payment tracking: a finalized run counts as paid once PaidAt has a value.
    public DateTime? PaidAt { get; set; }

    [StringLength(50)]
    public string PaymentMethod { get; set; } = "";

    [StringLength(100)]
    public string PaymentReference { get; set; } = "";

    public List<Payslip> Payslips { get; set; } = new();
}

public class Payslip
{
    public int Id { get; set; }

    public int PayrollRunId { get; set; }
    public PayrollRun? PayrollRun { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    // Snapshots: a payslip stays correct even if the employee is renamed or moved later.
    [StringLength(150)]
    public string EmployeeName { get; set; } = "";

    [StringLength(50)]
    public string Position { get; set; } = "";

    [StringLength(100)]
    public string Department { get; set; } = "";

    public PayType PayType { get; set; }

    [Precision(18, 2)] public decimal Rate { get; set; }
    [Precision(18, 2)] public decimal BasicPay { get; set; }

    // Basic pay after absences and lates. The 13th month pay will be based on this.
    [Precision(18, 2)] public decimal BasicEarned { get; set; }

    [Precision(18, 2)] public decimal GrossPay { get; set; }
    [Precision(18, 2)] public decimal TotalDeductions { get; set; }
    [Precision(18, 2)] public decimal TaxableIncome { get; set; }
    [Precision(18, 2)] public decimal NetPay { get; set; }

    [Precision(18, 2)] public decimal EmployerSss { get; set; }
    [Precision(18, 2)] public decimal EmployerPhilHealth { get; set; }
    [Precision(18, 2)] public decimal EmployerPagIbig { get; set; }

    public List<PayslipLine> Lines { get; set; } = new();
}

public class PayslipLine
{
    public int Id { get; set; }

    public int PayslipId { get; set; }
    public Payslip? Payslip { get; set; }

    public PayItemKind Kind { get; set; }

    [StringLength(20)]
    public string Code { get; set; } = "";

    [StringLength(100)]
    public string Description { get; set; } = "";

    [Precision(18, 2)]
    public decimal Amount { get; set; }

    public bool IsTaxable { get; set; }
    public bool CountsToward13thMonth { get; set; }
}

public static class PayslipCodes
{
    public const string Basic = "BASIC";
    public const string Earning = "EARN";
    public const string Absent = "ABSENT";
    public const string Late = "LATE";
    public const string Sss = "SSS";
    public const string PhilHealth = "PHIC";
    public const string PagIbig = "HDMF";
    public const string Tax = "TAX";
    public const string Deduction = "DEDUCT";
}