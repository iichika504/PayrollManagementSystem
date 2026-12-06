using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public interface IPayItemService
{
    // Pay item types
    Task<List<PayItemType>> GetTypesAsync(bool activeOnly = false);
    Task<string?> SaveTypeAsync(PayItemType type);
    Task<bool> DeleteTypeAsync(int id);

    // Assignments to employees
    Task<List<EmployeePayItem>> GetForEmployeeAsync(int employeeId);
    Task<string?> SaveAssignmentAsync(EmployeePayItem item);
    Task DeleteAssignmentAsync(int id);
}