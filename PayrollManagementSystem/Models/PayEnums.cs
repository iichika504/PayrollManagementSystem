namespace PayrollManagementSystem.Models;

public enum PayType
{
    Monthly,
    Daily
}

public enum PayFrequency
{
    Monthly,
    SemiMonthly,
    Weekly
}

public enum PayItemKind
{
    Earning,
    Deduction
}

public enum PayItemSchedule
{
    OneTime,
    EveryPayroll,
    MonthlySplit
}

public enum PayrollStatus
{
    Draft,
    Finalized
}

public enum ContributionSchedule
{
    SplitEveryPayroll,
    FirstPayrollOfMonth,
    LastPayrollOfMonth
}