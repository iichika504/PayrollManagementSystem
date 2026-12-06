using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public interface IAttendanceService
{
    Task<List<AttendanceRecord>> GetByDateAsync(DateTime date);
    Task<string?> SaveAsync(AttendanceRecord record);
    Task<string?> DeleteAsync(int id);
}