using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace PayrollManagementSystem.Models;

public enum RequestStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3
}

public class LeaveType
{
    public int Id { get; set; }

    [Required, StringLength(60)]
    public string Name { get; set; } = "";

    [Precision(5, 1)]
    public decimal DefaultDays { get; set; }

    public bool IsPaid { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

public class LeaveBalance
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }

    public int Year { get; set; }

    [Precision(5, 1)]
    public decimal Entitlement { get; set; }
}

public class LeaveRequest
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }

    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }

    [Precision(5, 1)]
    public decimal Days { get; set; }

    [StringLength(300)]
    public string Reason { get; set; } = "";

    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }

    [StringLength(50)]
    public string DecidedBy { get; set; } = "";

    [StringLength(300)]
    public string DecisionNote { get; set; } = "";
}

public class AttendanceCorrection
{
    public int Id { get; set; }

    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime Date { get; set; }
    public AttendanceStatus RequestedStatus { get; set; } = AttendanceStatus.Present;
    public TimeSpan? RequestedTimeIn { get; set; }
    public TimeSpan? RequestedTimeOut { get; set; }

    [StringLength(300)]
    public string Reason { get; set; } = "";

    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }

    [StringLength(50)]
    public string DecidedBy { get; set; } = "";

    [StringLength(300)]
    public string DecisionNote { get; set; } = "";
}

public class CompanyDocument
{
    public int Id { get; set; }

    [Required, StringLength(150)]
    public string Title { get; set; } = "";

    [StringLength(300)]
    public string Description { get; set; } = "";

    [StringLength(130)]
    public string FileName { get; set; } = "";

    [StringLength(120)]
    public string ContentType { get; set; } = "";

    public long SizeBytes { get; set; }

    public byte[] Data { get; set; } = Array.Empty<byte>();

    // Empty means the document is shared with every employee.
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    [StringLength(50)]
    public string UploadedBy { get; set; } = "";

    public bool IsActive { get; set; } = true;
}