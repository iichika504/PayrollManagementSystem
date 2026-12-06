using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Helpers;

public static class RateConverter
{
    public static decimal ToDailyRate(PayType payType, decimal rate, PayrollSettings settings)
    {
        return payType == PayType.Daily
            ? rate
            : Round2(rate * 12 / settings.MonthlyPaidFactor);
    }

    public static decimal ToMonthlyEquivalent(PayType payType, decimal rate, PayrollSettings settings)
    {
        return payType == PayType.Monthly
            ? rate
            : Round2(rate * settings.DailyPaidFactor / 12);
    }

    public static decimal ToHourlyRate(PayType payType, decimal rate, PayrollSettings settings)
    {
        return Round2(ToDailyRate(payType, rate, settings) / settings.HoursPerDay);
    }

    private static decimal Round2(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}