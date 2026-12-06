using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public record RateInfo(PayType PayType, decimal Rate);

public interface ISalaryHistoryService
{
    Task<List<SalaryHistory>> GetByEmployeeAsync(int employeeId);
    Task<string?> ChangeSalaryAsync(int employeeId, PayType payType, decimal rate,
                                    DateTime effectiveDate, string reason);
    Task<RateInfo?> GetRateAsOfAsync(int employeeId, DateTime date);
    Task SyncCurrentRatesAsync();
}