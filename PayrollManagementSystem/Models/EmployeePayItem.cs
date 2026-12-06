using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace PayrollManagementSystem.Models;

public class EmployeePayItem
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public int PayItemTypeId { get; set; }
    public PayItemType? PayItemType { get; set; }

    [Precision(18, 2)]
    public decimal Amount { get; set; }

    public PayItemSchedule Schedule { get; set; } = PayItemSchedule.EveryPayroll;

    public DateTime StartDate { get; set; } = DateTime.Today;

    public DateTime? EndDate { get; set; }

    [StringLength(250)]
    public string Remarks { get; set; } = "";
}