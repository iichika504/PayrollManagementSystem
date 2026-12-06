using System.Text;
using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

// Kept in memory so every request can check maintenance mode instantly.
public sealed class SystemState
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private volatile bool _maintenance;
    private volatile string _message = "";

    public SystemState(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public DateTime StartedAt { get; } = DateTime.UtcNow;
    public bool Maintenance => _maintenance;
    public string Message => _message;

    public void Set(bool on, string message)
    {
        _maintenance = on;
        _message = message ?? "";
    }

    public async Task LoadAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings? settings = await db.SecuritySettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync();
        Set(settings?.MaintenanceMode ?? false, settings?.MaintenanceMessage ?? "");
    }
}

public static class DefaultData
{
    // Starting leave types, created once. Edit them under Leave, then Types.
    public static async Task EnsureAsync(IDbContextFactory<ApplicationDbContext> factory)
    {
        await using var db = await factory.CreateDbContextAsync();

        if (await db.LeaveTypes.AnyAsync())
            return;

        db.LeaveTypes.AddRange(
            new LeaveType { Name = "Vacation leave", DefaultDays = 5, IsPaid = true },
            new LeaveType { Name = "Sick leave", DefaultDays = 5, IsPaid = true },
            new LeaveType { Name = "Emergency leave", DefaultDays = 3, IsPaid = true },
            new LeaveType { Name = "Unpaid leave", DefaultDays = 0, IsPaid = false });

        await db.SaveChangesAsync();
    }
}

public static class BackupFiles
{
    public static async Task<string> CreateAsync(ApplicationDbContext db, string folder, bool auto)
    {
        Directory.CreateDirectory(folder);

        string name = $"payroll-{(auto ? "auto-" : "")}{DateTime.Now:yyyyMMdd-HHmmss}.db";
        string path = Path.Combine(folder, name);

        // Quotes and braces are escaped because the path is placed inside a SQL command.
        string escaped = path.Replace("'", "''").Replace("{", "{{").Replace("}", "}}");

        await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{escaped}'");
        return name;
    }

    // Keeps the newest automatic backups. Manual backups are never removed.
    public static void Prune(string folder, int keep)
    {
        if (!Directory.Exists(folder))
            return;

        var old = new DirectoryInfo(folder).GetFiles("payroll-auto-*.db")
            .OrderByDescending(f => f.CreationTimeUtc)
            .Skip(Math.Max(1, keep))
            .ToList();

        foreach (FileInfo file in old)
        {
            try
            {
                file.Delete();
            }
            catch (Exception)
            {
            }
        }
    }
}

public sealed class BackupWorker : BackgroundService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<BackupWorker> _logger;

    public BackupWorker(IDbContextFactory<ApplicationDbContext> factory, IWebHostEnvironment env, ILogger<BackupWorker> logger)
    {
        _factory = factory;
        _env = env;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Automatic backup failed: {Message}", ex.Message);
                }

                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // The app is shutting down.
        }
    }

    private async Task RunOnceAsync(CancellationToken token)
    {
        await using var db = await _factory.CreateDbContextAsync(token);

        SecuritySettings? settings = await db.SecuritySettings.OrderBy(s => s.Id).FirstOrDefaultAsync(token);
        if (settings is null || !settings.AutoBackupEnabled)
            return;

        DateTime now = DateTime.Now;

        if (now.Hour < settings.AutoBackupHour)
            return;

        if (settings.LastAutoBackupAt is DateTime last && last.ToLocalTime().Date == now.Date)
            return;

        string folder = BackupService.GetFolder(_env);
        string name = await BackupFiles.CreateAsync(db, folder, auto: true);

        settings.LastAutoBackupAt = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { Username = "system", Action = "backup.auto", Target = name });
        await db.SaveChangesAsync(token);

        BackupFiles.Prune(folder, settings.BackupKeepCount);
    }
}

public sealed record ControlSettings(bool Maintenance, string Message, bool AutoBackup, int Hour, int Keep, DateTime? LastAuto);

public sealed record HealthReport(string DatabaseFile, long DatabaseBytes, string Integrity, int ForeignKeyProblems,
    int Employees, int Accounts, int ActiveAccounts, int Payslips, long AuditEntries, int BackupCount,
    DateTime? LastBackup, TimeSpan Uptime);

public interface IControlService
{
    Task<ControlSettings?> GetAsync();
    Task<string?> SaveMaintenanceAsync(bool on, string message);
    Task<string?> SaveAutoBackupAsync(bool enabled, int hour, int keep);
    Task<HealthReport?> CheckHealthAsync();
    Task<string?> ForceSignOutAsync(int accountId);
    Task<string?> ForceSignOutAllAsync();
    Task<byte[]?> ExportAuditAsync(AuditQuery query);
}

public sealed class ControlService : IControlService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;
    private readonly SystemState _state;
    private readonly IWebHostEnvironment _env;

    public ControlService(IDbContextFactory<ApplicationDbContext> factory, UserSession session,
        IAuditService audit, SystemState state, IWebHostEnvironment env)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
        _state = state;
        _env = env;
    }

    private async Task<bool> AllowedAsync(string permission)
    {
        await _session.EnsureAsync();
        return _session.Can(permission);
    }

    private static async Task<SecuritySettings> LoadSettingsAsync(ApplicationDbContext db)
    {
        SecuritySettings? settings = await db.SecuritySettings.OrderBy(s => s.Id).FirstOrDefaultAsync();

        if (settings is null)
        {
            settings = new SecuritySettings();
            db.SecuritySettings.Add(settings);
        }

        return settings;
    }

    public async Task<ControlSettings?> GetAsync()
    {
        if (!await AllowedAsync(Permissions.SystemSecurity))
            return null;

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings? s = await db.SecuritySettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync();
        s ??= new SecuritySettings();

        return new ControlSettings(s.MaintenanceMode, s.MaintenanceMessage, s.AutoBackupEnabled,
            s.AutoBackupHour, s.BackupKeepCount, s.LastAutoBackupAt);
    }

    public async Task<string?> SaveMaintenanceAsync(bool on, string message)
    {
        if (!await AllowedAsync(Permissions.SystemSecurity))
            return "You do not have permission to change maintenance mode.";

        string text = SelfServiceRules.Cut(message, 300);

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await LoadSettingsAsync(db);

        settings.MaintenanceMode = on;
        settings.MaintenanceMessage = text;
        await db.SaveChangesAsync();

        _state.Set(on, text);
        await _audit.LogAsync(on ? "maintenance.on" : "maintenance.off", "system", text);
        return null;
    }

    public async Task<string?> SaveAutoBackupAsync(bool enabled, int hour, int keep)
    {
        if (!await AllowedAsync(Permissions.SystemSecurity))
            return "You do not have permission to change backup settings.";

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await LoadSettingsAsync(db);

        settings.AutoBackupEnabled = enabled;
        settings.AutoBackupHour = Math.Clamp(hour, 0, 23);
        settings.BackupKeepCount = Math.Clamp(keep, 1, 90);
        await db.SaveChangesAsync();

        await _audit.LogAsync("backup.settings", "automatic backups", enabled ? $"on, from {settings.AutoBackupHour}:00, keep {settings.BackupKeepCount}" : "off");
        return null;
    }

    public async Task<HealthReport?> CheckHealthAsync()
    {
        if (!await AllowedAsync(Permissions.SystemSecurity))
            return null;

        await using var db = await _factory.CreateDbContextAsync();

        string file = "";

        try
        {
            file = Path.GetFullPath(db.Database.GetDbConnection().DataSource);
        }
        catch (Exception)
        {
        }

        long size = !string.IsNullOrEmpty(file) && File.Exists(file) ? new FileInfo(file).Length : 0;

        string integrity;

        try
        {
            List<string> lines = await db.Database
                .SqlQueryRaw<string>("SELECT integrity_check AS Value FROM pragma_integrity_check()")
                .ToListAsync();

            integrity = lines.Count == 1 && lines[0] == "ok" ? "ok" : string.Join("; ", lines.Take(5));
        }
        catch (Exception ex)
        {
            integrity = "The check could not run: " + ex.Message;
        }

        int foreignKeyProblems;

        try
        {
            List<int> counts = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM pragma_foreign_key_check()")
                .ToListAsync();

            foreignKeyProblems = counts.FirstOrDefault();
        }
        catch (Exception)
        {
            foreignKeyProblems = -1;
        }

        string folder = BackupService.GetFolder(_env);
        FileInfo[] backups = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("payroll-*.db") : Array.Empty<FileInfo>();

        return new HealthReport(
            file, size, integrity, foreignKeyProblems,
            await db.Employees.CountAsync(),
            await db.UserAccounts.CountAsync(),
            await db.UserAccounts.CountAsync(a => a.Status == AccountStatus.Active),
            await db.Payslips.CountAsync(),
            await db.AuditLogs.LongCountAsync(),
            backups.Length,
            backups.Length == 0 ? null : backups.Max(b => b.CreationTime),
            DateTime.UtcNow - _state.StartedAt);
    }

    public async Task<string?> ForceSignOutAsync(int accountId)
    {
        if (!await AllowedAsync(Permissions.SystemSecurity))
            return "You do not have permission to sign users out.";

        await using var db = await _factory.CreateDbContextAsync();

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null) return "Account not found.";
        if (account.Role == AppRole.SuperAdmin && !_session.IsSuperAdmin) return "Only the Super Administrator can sign out that account.";
        if (account.Id == _session.AccountId) return "Use Sign out for your own account.";

        account.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();

        await _audit.LogAsync("session.forced.signout", account.Username);
        return null;
    }

    public async Task<string?> ForceSignOutAllAsync()
    {
        if (!await AllowedAsync(Permissions.SystemSecurity))
            return "You do not have permission to sign users out.";

        await using var db = await _factory.CreateDbContextAsync();

        List<UserAccount> accounts = await db.UserAccounts.Where(a => a.Id != _session.AccountId && (_session.IsSuperAdmin || a.Role != AppRole.SuperAdmin)).ToListAsync();

        foreach (UserAccount account in accounts)
            account.SecurityStamp = Guid.NewGuid().ToString("N");

        await db.SaveChangesAsync();
        await _audit.LogAsync("session.forced.signout.all", "everyone else", $"{accounts.Count} account(s).");
        return null;
    }

    public async Task<byte[]?> ExportAuditAsync(AuditQuery q)
    {
        if (!await AllowedAsync(Permissions.SystemAudit))
            return null;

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

        List<AuditLog> rows = await query.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(10000).ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("When,User,Action,Target,Details,From");

        foreach (AuditLog row in rows)
        {
            sb.AppendLine(string.Join(",",
                Csv(row.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                Csv(row.Username), Csv(row.Action), Csv(row.Target), Csv(row.Details), Csv(row.IpAddress)));
        }

        await _audit.LogAsync("audit.exported", "audit log", $"{rows.Count} row(s).");

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return utf8.GetPreamble().Concat(utf8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Csv(string? value)
    {
        string text = ReportFormatter.SafeText(value ?? "");
        bool quote = text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r');
        return quote ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}