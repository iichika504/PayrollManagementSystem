namespace PayrollManagementSystem.Helpers;

public record ContributionResult(
    decimal SssEmployee,
    decimal SssEmployer,
    decimal PhilHealthEmployee,
    decimal PhilHealthEmployer,
    decimal PagIbigEmployee,
    decimal PagIbigEmployer,
    decimal WithholdingTax)
{
    public decimal TotalEmployeeContributions =>
        SssEmployee + PhilHealthEmployee + PagIbigEmployee;

    public decimal TotalDeductions =>
        TotalEmployeeContributions + WithholdingTax;
}

public static class ContributionCalculator
{
    // ===== RATES: verified November 2026. Update here when the law changes. =====

    // SSS
    private const decimal SssEmployeeRate = 0.05m;
    private const decimal SssEmployerRate = 0.10m;
    private const decimal SssMinMsc = 5_000m;
    private const decimal SssMaxMsc = 35_000m;
    private const decimal SssMscStep = 500m;

    // PhilHealth
    private const decimal PhilHealthRate = 0.05m;
    private const decimal PhilHealthFloor = 10_000m;
    private const decimal PhilHealthCeiling = 100_000m;

    // Pag-IBIG
    private const decimal PagIbigEmployeeRate = 0.02m;
    private const decimal PagIbigLowEmployeeRate = 0.01m;
    private const decimal PagIbigEmployerRate = 0.02m;
    private const decimal PagIbigLowSalaryLimit = 1_500m;
    private const decimal PagIbigMaxFundSalary = 10_000m;

    // ===== MAIN METHOD =====

    public static ContributionResult Compute(decimal monthlySalary)
    {
        // SSS
        decimal msc = GetSssMsc(monthlySalary);
        decimal ec = msc < 15_000m ? 10m : 30m;   // employer-only EC; boundary to be verified
        decimal sssEmployee = Round2(msc * SssEmployeeRate);
        decimal sssEmployer = Round2(msc * SssEmployerRate + ec);

        // PhilHealth
        decimal phBase = Math.Clamp(monthlySalary, PhilHealthFloor, PhilHealthCeiling);
        decimal phPremium = Round2(phBase * PhilHealthRate);
        decimal phEmployee = Round2(phPremium / 2);
        decimal phEmployer = phPremium - phEmployee;

        // Pag-IBIG
        decimal fundSalary = Math.Min(monthlySalary, PagIbigMaxFundSalary);
        decimal pagIbigEmployeeRate = monthlySalary <= PagIbigLowSalaryLimit
            ? PagIbigLowEmployeeRate
            : PagIbigEmployeeRate;
        decimal pagIbigEmployee = Round2(fundSalary * pagIbigEmployeeRate);
        decimal pagIbigEmployer = Round2(fundSalary * PagIbigEmployerRate);

        // Tax
        decimal taxableIncome = monthlySalary - sssEmployee - phEmployee - pagIbigEmployee;
        decimal tax = ComputeMonthlyWithholdingTax(taxableIncome);

        return new ContributionResult(
            sssEmployee, sssEmployer,
            phEmployee, phEmployer,
            pagIbigEmployee, pagIbigEmployer,
            tax);
    }

    public static decimal GetSssMsc(decimal monthlySalary)
    {
        decimal msc = Math.Round(monthlySalary / SssMscStep, MidpointRounding.AwayFromZero)
                      * SssMscStep;
        return Math.Clamp(msc, SssMinMsc, SssMaxMsc);
    }

    public static decimal ComputeMonthlyWithholdingTax(decimal monthlyTaxableIncome)
    {
        return ComputeWithholdingTax(monthlyTaxableIncome, 12);
    }

    // periodsPerYear: 12 monthly, 24 semi-monthly, 52 weekly.
    public static decimal ComputeWithholdingTax(decimal taxableForPeriod, int periodsPerYear)
    {
        if (taxableForPeriod <= 0)
            return 0m;

        decimal annual = taxableForPeriod * periodsPerYear;
        decimal annualTax;

        if (annual <= 250_000m)
            annualTax = 0m;
        else if (annual <= 400_000m)
            annualTax = (annual - 250_000m) * 0.15m;
        else if (annual <= 800_000m)
            annualTax = 22_500m + (annual - 400_000m) * 0.20m;
        else if (annual <= 2_000_000m)
            annualTax = 102_500m + (annual - 800_000m) * 0.25m;
        else if (annual <= 8_000_000m)
            annualTax = 402_500m + (annual - 2_000_000m) * 0.30m;
        else
            annualTax = 2_202_500m + (annual - 8_000_000m) * 0.35m;

        return Round2(annualTax / periodsPerYear);
    }

    private static decimal Round2(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}