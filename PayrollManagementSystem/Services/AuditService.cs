using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

public sealed class AuditService : IAuditService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;

    public AuditService(IDbContextFactory<ApplicationDbContext> factory, UserSession session)
    {
        _factory = factory;
        _session = session;
    }

    // Records an action by the signed-in user. A logging problem never stops the real work.
    public async Task LogAsync(string action, string target = "", string details = "")
    {
        try
        {
            await _session.EnsureAsync();

            await WriteAsync(
                _session.IsAuthenticated ? _session.Username : "system",
                _session.IsAuthenticated ? _session.AccountId : null,
                action, target, details, null);
        }
        catch (Exception)
        {
        }
    }

    // For actions where nobody is signed in yet (sign-in, key use).
    public async Task LogAsAsync(string username, int? accountId, string action, string target = "", string details = "", string? ip = null)
    {
        try
        {
            await WriteAsync(username, accountId, action, target, details, ip);
        }
        catch (Exception)
        {
        }
    }

    private async Task WriteAsync(string username, int? accountId, string action, string target, string details, string? ip)
    {
        await using var db = await _factory.CreateDbContextAsync();

        db.AuditLogs.Add(new AuditLog
        {
            At = DateTime.UtcNow,
            AccountId = accountId,
            Username = Cut(username, 50),
            Action = Cut(action, 60),
            Target = Cut(target, 150),
            Details = Cut(details, 500),
            IpAddress = Cut(ip ?? "", 45)
        });

        await db.SaveChangesAsync();
    }

    private static string Cut(string value, int max) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= max ? value : value.Substring(0, max);

    public async Task<AuditPage> QueryAsync(AuditQuery q)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemAudit))
            return new AuditPage(new List<AuditLog>(), 0);

        await using var db = await _factory.CreateDbContextAsync();

        IQueryable<AuditLog> query = db.AuditLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(q.Action))
            query = query.Where(a => a.Action == q.Action);

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            string term = q.Search.Trim();
            query = query.Where(a => a.Username.Contains(term) || a.Target.Contains(term) || a.Details.Contains(term));
        }

        if (q.From is DateTime fromValue)
        {
            DateTime utcFrom = fromValue.Date.ToUniversalTime();
            query = query.Where(a => a.At >= utcFrom);
        }

        if (q.To is DateTime toValue)
        {
            DateTime utcTo = toValue.Date.AddDays(1).ToUniversalTime();
            query = query.Where(a => a.At < utcTo);
        }

        int total = await query.CountAsync();

        int page = Math.Max(1, q.Page);
        int size = Math.Clamp(q.PageSize, 5, 100);

        List<AuditLog> items = await query
            .OrderByDescending(a => a.At)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync();

        return new AuditPage(items, total);
    }

    public async Task<List<string>> GetActionsAsync()
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemAudit))
            return new List<string>();

        await using var db = await _factory.CreateDbContextAsync();

        return await db.AuditLogs.AsNoTracking()
            .Select(a => a.Action)
            .Distinct()
            .OrderBy(a => a)
            .ToListAsync();
    }
}