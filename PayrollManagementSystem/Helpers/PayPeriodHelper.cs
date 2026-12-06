using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Helpers;

public record PayPeriod(DateTime Start, DateTime End);

public static class PayPeriodHelper
{
    public static int PeriodsPerYear(PayFrequency frequency)
    {
        return frequency switch
        {
            PayFrequency.Monthly => 12,
            PayFrequency.SemiMonthly => 24,
            _ => 52
        };
    }

    // Monthly:      1st to last day of the month.
    // Semi-monthly: 1st to 15th, or 16th to last day.
    // Weekly:       the date given is the first day, and the period lasts 7 days.
    public static PayPeriod GetPeriod(PayFrequency frequency, DateTime anyDate)
    {
        DateTime d = anyDate.Date;
        int lastDay = DateTime.DaysInMonth(d.Year, d.Month);

        if (frequency == PayFrequency.Monthly)
            return new PayPeriod(new DateTime(d.Year, d.Month, 1), new DateTime(d.Year, d.Month, lastDay));

        if (frequency == PayFrequency.SemiMonthly)
        {
            return d.Day <= 15
                ? new PayPeriod(new DateTime(d.Year, d.Month, 1), new DateTime(d.Year, d.Month, 15))
                : new PayPeriod(new DateTime(d.Year, d.Month, 16), new DateTime(d.Year, d.Month, lastDay));
        }

        return new PayPeriod(d, d.AddDays(6));
    }

    public static bool IsFirstHalf(PayPeriod period) => period.End.Day <= 15;
}