using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PayrollManagementSystem.Models;

public class AttendanceRecord
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime Date { get; set; } = DateTime.Today;

    public TimeSpan? TimeIn { get; set; }
    public TimeSpan? TimeOut { get; set; }

    public AttendanceStatus Status { get; set; } = AttendanceStatus.Present;

    [StringLength(250)]
    public string Remarks { get; set; } = "";

    [NotMapped]
    public double HoursWorked =>
        TimeIn is { } timeIn && TimeOut is { } timeOut && timeOut > timeIn
            ? Math.Round((timeOut - timeIn).TotalHours, 2)
            : 0;
}