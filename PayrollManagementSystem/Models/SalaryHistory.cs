using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace PayrollManagementSystem.Models;

public class SalaryHistory
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public PayType PayType { get; set; }

    [Precision(18, 2)]
    public decimal Rate { get; set; }

    public DateTime EffectiveDate { get; set; } = DateTime.Today;

    [StringLength(250)]
    public string Reason { get; set; } = "";

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}