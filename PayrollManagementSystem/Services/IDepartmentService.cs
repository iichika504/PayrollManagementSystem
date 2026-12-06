using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services
{
    public interface IDepartmentService
    {
        Task<List<Department>> GetAllAsync();
        Task AddAsync(Department department);
        Task UpdateAsync(Department department);
        Task<bool> DeleteAsync(int id);
    }
}
