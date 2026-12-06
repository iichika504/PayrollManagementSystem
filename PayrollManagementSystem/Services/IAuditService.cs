using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public sealed class AuditQuery
{
    public string? Search { get; set; }
    public string? Action { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed record AuditPage(List<AuditLog> Items, int Total);

public interface IAuditService
{
    Task LogAsync(string action, string target = "", string details = "");
    Task LogAsAsync(string username, int? accountId, string action, string target = "", string details = "", string? ip = null);
    Task<AuditPage> QueryAsync(AuditQuery query);
    Task<List<string>> GetActionsAsync();
}