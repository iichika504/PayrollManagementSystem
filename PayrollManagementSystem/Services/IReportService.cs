using PayrollManagementSystem.DTOs;

namespace PayrollManagementSystem.Services;

public interface IReportService
{
    Task<ReportResult> GenerateAsync(ReportType type, ReportFilter filter);
}