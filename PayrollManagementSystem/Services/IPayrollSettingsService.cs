using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public interface IPayrollSettingsService
{
    Task<PayrollSettings> GetAsync();
    Task SaveAsync(PayrollSettings settings);
    Task SaveBrandingAsync(PayrollSettings settings);
    Task<string?> SaveLogoAsync(byte[] imageBytes);
    Task ClearLogoAsync();
}