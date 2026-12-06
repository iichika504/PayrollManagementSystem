using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public record PayrollAttention(int Drafts, int Unpaid);

public interface IPayrollService
{
    Task<List<PayrollRun>> GetRunsAsync();
    Task<List<PayrollRun>> GetFinalizedRunsAsync();
    Task<PayrollRun?> GetRunAsync(int id);
    Task<List<Payslip>> GetPayslipsAsync(int runId);
    Task<Payslip?> GetPayslipAsync(int id);
    Task<PayrollAttention> GetAttentionAsync();

    Task<string?> CreateRunAsync(DateTime periodDate, DateTime payDate);
    Task<string?> ComputeAsync(int runId);
    Task<string?> FinalizeAsync(int runId);
    Task<string?> ReopenAsync(int runId);
    Task<string?> DeleteRunAsync(int runId);

    Task<string?> MarkPaidAsync(int runId, DateTime paidOn, string method, string reference);
    Task<string?> MarkUnpaidAsync(int runId);
}