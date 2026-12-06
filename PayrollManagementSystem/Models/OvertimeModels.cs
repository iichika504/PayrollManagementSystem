using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace PayrollManagementSystem.Models;

public class OvertimeRequest
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime Date { get; set; }

    [Precision(4, 1)]
    public decimal Hours { get; set; }

    [StringLength(300)]
    public string Reason { get; set; } = "";

    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }

    [StringLength(50)]
    public string DecidedBy { get; set; } = "";

    [StringLength(300)]
    public string DecisionNote { get; set; } = "";

    // Set on approval: the pay item that carries this overtime into payroll.
    public int? PayItemId { get; set; }

    [Precision(18, 2)]
    public decimal Amount { get; set; }
}