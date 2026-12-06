using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace PayrollManagementSystem.Models;

public class PayrollSettings
{
    public int Id { get; set; }

    // ----- Company and branding -----
    [StringLength(150)]
    public string CompanyName { get; set; } = "Your Company Name";

    [StringLength(250)]
    public string CompanyAddress { get; set; } = "";

    public string LogoDataUrl { get; set; } = "";

    [StringLength(7)]
    public string PrimaryColor { get; set; } = "#4F46E5";

    [StringLength(7)]
    public string SecondaryColor { get; set; } = "#0EA5E9";

    [StringLength(40)]
    public string FontFamily { get; set; } = "Inter";

    [Range(0, 24)]
    public int BorderRadius { get; set; } = 12;

    // ----- Interface options -----
    [Range(90, 120)]
    public int FontScale { get; set; } = 100;

    // 0 = soft shadow, 1 = outlined, 2 = flat
    public int CardStyle { get; set; }

    // 0 = floating, 1 = flat
    public int SidebarStyle { get; set; }

    [StringLength(150)]
    public string LoginMessage { get; set; } = "";

    // ----- Pay rules -----
    public PayFrequency PayFrequency { get; set; } = PayFrequency.SemiMonthly;

    [Range(200, 400)]
    public int MonthlyPaidFactor { get; set; } = 365;

    [Range(200, 400)]
    public int DailyPaidFactor { get; set; } = 313;

    [Precision(4, 2)]
    public decimal HoursPerDay { get; set; } = 8;

    public TimeSpan WorkStartTime { get; set; } = new TimeSpan(8, 0, 0);

    [Range(0, 120)]
    public int LateGraceMinutes { get; set; }

    public ContributionSchedule ContributionSchedule { get; set; } = ContributionSchedule.SplitEveryPayroll;

    // Overtime pay = hourly rate x hours x this multiplier. One flat multiplier for all overtime.
    [Range(1, 3)]
    [Precision(4, 2)]
    public decimal OvertimeMultiplier { get; set; } = 1.25m;

    public PayrollSettings Clone() => (PayrollSettings)MemberwiseClone();
}