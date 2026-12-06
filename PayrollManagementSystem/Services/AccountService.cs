using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;

namespace PayrollManagementSystem.Services;

public sealed class AccountService : IAccountService
{
    private static readonly PasswordHasher<UserAccount> Hasher = new();
    private static readonly UserAccount DummyUser = new();
    private static readonly string DummyHash = Hasher.HashPassword(DummyUser, Guid.NewGuid().ToString("N"));
    private static readonly Regex UsernamePattern = new("^[A-Za-z0-9._-]{3,30}$", RegexOptions.Compiled);

    private const string GenericLoginError = "Invalid username or password.";
    private const string GenericKeyError = "That username and access key do not match, or the key has expired or was already used.";

    private readonly IDbContextFactory<ApplicationDbContext> _factory;
    private readonly UserSession _session;
    private readonly IAuditService _audit;
    private readonly IWebHostEnvironment _env;

    public AccountService(
        IDbContextFactory<ApplicationDbContext> factory,
        UserSession session,
        IAuditService audit,
        IWebHostEnvironment env)
    {
        _factory = factory;
        _session = session;
        _audit = audit;
        _env = env;
    }

    // ===== Helpers =====

    private static string Normalize(string? username) => (username ?? "").Trim().ToUpperInvariant();

    private static string NewStamp() => Guid.NewGuid().ToString("N");

    private static async Task<SecuritySettings> GetSettingsAsync(ApplicationDbContext db) =>
        await db.SecuritySettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync() ?? new SecuritySettings();

    private static KeyIssueResult KeyFail(string error) =>
        new(false, error, "", "", "", default, KeyPurpose.Activation);

    // Super Administrator manages every account. HR manages employee accounts only.
    private string? CanManage(UserAccount target)
    {
        if (_session.IsSuperAdmin)
            return null;

        if (target.Role == AppRole.SuperAdmin)
            return "Only the Super Administrator can manage this account.";

        if (_session.Can(Permissions.SystemUsers) && (int)target.Role > (int)_session.Role)
            return null;

        if (target.Role == AppRole.Employee && _session.Can(Permissions.AccountsInvite))
            return null;

        return "You do not have permission to manage this account.";
    }

    private async Task<(string Key, DateTime Expires)> CreateKeyAsync(
        ApplicationDbContext db, UserAccount account, KeyPurpose purpose, int minutes)
    {
        var open = await db.AccessKeys
            .Where(k => k.UserAccountId == account.Id && k.UsedAt == null && k.RevokedAt == null)
            .ToListAsync();

        foreach (AccessKey old in open)
            old.RevokedAt = DateTime.UtcNow;

        string key = AccessKeyHelper.Generate();
        DateTime expires = DateTime.UtcNow.AddMinutes(minutes);

        db.AccessKeys.Add(new AccessKey
        {
            UserAccountId = account.Id,
            Purpose = purpose,
            KeyHash = AccessKeyHelper.Hash(AccessKeyHelper.Normalize(key)),
            ExpiresAt = expires,
            CreatedBy = _session.IsAuthenticated ? _session.Username : "system"
        });

        return (key, expires);
    }

    private void TryDeleteSuperAdminKeyFile()
    {
        try
        {
            string path = Path.Combine(_env.ContentRootPath, AccessBootstrapper.KeyFileName);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
        }
    }

    // ===== Sign-in =====

    public async Task<LoginResult> ValidateLoginAsync(string username, string password, string? ip)
    {
        string normalized = Normalize(username);

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await GetSettingsAsync(db);

        UserAccount? account = normalized.Length == 0
            ? null
            : await db.UserAccounts.Include(a => a.Employee).FirstOrDefaultAsync(a => a.UsernameNormalized == normalized);

        if (account is null)
        {
            // Same amount of work as a real sign-in, so timing does not reveal which usernames exist.
            Hasher.VerifyHashedPassword(DummyUser, DummyHash, password ?? "");
            await _audit.LogAsAsync(username ?? "", null, "login.failed", username ?? "", "Unknown username.", ip);
            return new LoginResult(false, null, GenericLoginError);
        }

        // These states are logged but not revealed: the person sees the same message as for a wrong password.
        if (account.Status == AccountStatus.Disabled)
        {
            await _audit.LogAsAsync(account.Username, account.Id, "login.blocked", account.Username, "Account is disabled.", ip);
            Hasher.VerifyHashedPassword(DummyUser, DummyHash, password ?? "");
            return new LoginResult(false, null, GenericLoginError);
        }

        if (account.Status == AccountStatus.PendingActivation || string.IsNullOrEmpty(account.PasswordHash))
        {
            await _audit.LogAsAsync(account.Username, account.Id, "login.blocked", account.Username, "Account is not activated yet.", ip);
            Hasher.VerifyHashedPassword(DummyUser, DummyHash, password ?? "");
            return new LoginResult(false, null, GenericLoginError);
        }

        if (account.LockoutEnd is DateTime until && until > DateTime.UtcNow)
        {
            int minutes = Math.Max(1, (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes));
            await _audit.LogAsAsync(account.Username, account.Id, "login.locked", account.Username, "Sign-in attempted while locked.", ip);
            return new LoginResult(false, null, $"Too many failed attempts. Try again in {minutes} minute(s).");
        }

        PasswordVerificationResult verification = Hasher.VerifyHashedPassword(account, account.PasswordHash, password ?? "");

        if (verification == PasswordVerificationResult.Failed)
        {
            account.FailedLoginCount++;
            bool lockNow = account.FailedLoginCount >= settings.MaxFailedAttempts;

            if (lockNow)
            {
                account.LockoutEnd = DateTime.UtcNow.AddMinutes(settings.LockoutMinutes);
                account.FailedLoginCount = 0;
            }

            await db.SaveChangesAsync();

            await _audit.LogAsAsync(account.Username, account.Id,
                lockNow ? "login.lockout" : "login.failed", account.Username,
                lockNow ? "Account locked after repeated failures." : "Wrong password.", ip);

            return new LoginResult(false, null, lockNow
                ? $"Too many failed attempts. This account is locked for {settings.LockoutMinutes} minute(s)."
                : GenericLoginError);
        }

        if (account.Role == AppRole.Employee && account.Employee is not null && !account.Employee.IsActive)
        {
            await _audit.LogAsAsync(account.Username, account.Id, "login.blocked", account.Username, "Employee record is inactive.", ip);
            return new LoginResult(false, null, "Your employee record is not active. Please contact HR.");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            account.PasswordHash = Hasher.HashPassword(account, password ?? "");

        account.FailedLoginCount = 0;
        account.LockoutEnd = null;
        account.LastLoginAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        await _audit.LogAsAsync(account.Username, account.Id, "login.success", account.Username, "", ip);
        return new LoginResult(true, account, "");
    }

    public ClaimsPrincipal CreatePrincipal(UserAccount account)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new(ClaimTypes.Name, account.Username),
            new(ClaimTypes.Role, account.Role.ToString()),
            new("display_name", account.DisplayName),
            new("stamp", account.SecurityStamp)
        };

        if (account.EmployeeId is int employeeId)
            claims.Add(new Claim("employee_id", employeeId.ToString()));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public async Task<int> GetSessionHoursAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return (await GetSettingsAsync(db)).SessionHours;
    }

    public async Task<int> GetMinPasswordLengthAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return (await GetSettingsAsync(db)).MinPasswordLength;
    }

    // ===== Using an access key (activation and password reset) =====

    public async Task<RedeemResult> RedeemKeyAsync(string username, string key, string newPassword, string? ip)
    {
        string normalizedUser = Normalize(username);
        string normalizedKey = AccessKeyHelper.Normalize(key);

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await GetSettingsAsync(db);

        UserAccount? account = normalizedUser.Length == 0 || normalizedKey.Length != AccessKeyHelper.KeyLength
            ? null
            : await db.UserAccounts.FirstOrDefaultAsync(a => a.UsernameNormalized == normalizedUser);

        if (account is null)
        {
            await _audit.LogAsAsync(username ?? "", null, "key.failed", username ?? "", "Unknown username or malformed key.", ip);
            return new RedeemResult(false, GenericKeyError, "");
        }

        if (account.Status == AccountStatus.Disabled)
        {
            await _audit.LogAsAsync(account.Username, account.Id, "key.failed", account.Username, "Account is disabled.", ip);
            return new RedeemResult(false, "This account is disabled. Please contact the administrator.", "");
        }

        AccessKey? candidate = await db.AccessKeys
            .Where(k => k.UserAccountId == account.Id && k.UsedAt == null && k.RevokedAt == null)
            .OrderByDescending(k => k.CreatedAt)
            .FirstOrDefaultAsync();

        if (candidate is null || candidate.ExpiresAt <= DateTime.UtcNow)
        {
            await _audit.LogAsAsync(account.Username, account.Id, "key.failed", account.Username, "No valid key.", ip);
            return new RedeemResult(false, GenericKeyError, "");
        }

        if (!AccessKeyHelper.Matches(normalizedKey, candidate.KeyHash))
        {
            candidate.FailedAttempts++;
            bool revoke = candidate.FailedAttempts >= settings.MaxFailedAttempts;

            if (revoke)
                candidate.RevokedAt = DateTime.UtcNow;

            await db.SaveChangesAsync();

            await _audit.LogAsAsync(account.Username, account.Id,
                revoke ? "key.revoked" : "key.failed", account.Username,
                revoke ? "Key revoked after too many wrong attempts." : "Wrong key.", ip);

            return new RedeemResult(false, GenericKeyError, "");
        }

        // The key is correct. A weak password is rejected without using up the key.
        string? policyError = PasswordPolicy.Validate(newPassword, account.Username, settings.MinPasswordLength);
        if (policyError is not null)
            return new RedeemResult(false, policyError, "");

        bool wasPending = account.Status == AccountStatus.PendingActivation;

        account.PasswordHash = Hasher.HashPassword(account, newPassword);
        account.Status = AccountStatus.Active;
        account.SecurityStamp = NewStamp();
        account.FailedLoginCount = 0;
        account.LockoutEnd = null;
        account.PasswordChangedAt = DateTime.UtcNow;
        candidate.UsedAt = DateTime.UtcNow;

        var others = await db.AccessKeys
            .Where(k => k.UserAccountId == account.Id && k.UsedAt == null && k.RevokedAt == null && k.Id != candidate.Id)
            .ToListAsync();

        foreach (AccessKey other in others)
            other.RevokedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();

        await _audit.LogAsAsync(account.Username, account.Id,
            wasPending ? "account.activated" : "password.reset", account.Username, "", ip);

        if (account.Role == AppRole.SuperAdmin)
            TryDeleteSuperAdminKeyFile();

        return new RedeemResult(true, "", account.Username);
    }

    // ===== Signed-in user =====

    public async Task<string?> ChangePasswordAsync(string currentPassword, string newPassword)
    {
        await _session.EnsureAsync();

        if (!_session.IsAuthenticated)
            return "Please sign in again.";

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await GetSettingsAsync(db);

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == _session.AccountId);
        if (account is null || account.Status != AccountStatus.Active)
            return "Your account is not available.";

        if (Hasher.VerifyHashedPassword(account, account.PasswordHash, currentPassword ?? "") == PasswordVerificationResult.Failed)
        {
            await _audit.LogAsync("password.change.failed", account.Username, "Wrong current password.");
            return "The current password is not correct.";
        }

        string? policyError = PasswordPolicy.Validate(newPassword, account.Username, settings.MinPasswordLength);
        if (policyError is not null)
            return policyError;

        account.PasswordHash = Hasher.HashPassword(account, newPassword);
        account.SecurityStamp = NewStamp();
        account.PasswordChangedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        await _audit.LogAsync("password.changed", account.Username);
        return null;
    }

    // ===== Creating accounts and issuing keys =====

    public async Task<KeyIssueResult> InviteEmployeeAsync(int employeeId)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.AccountsInvite))
            return KeyFail("You do not have permission to manage employee access.");

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await GetSettingsAsync(db);

        Employee? employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null)
            return KeyFail("Employee not found.");

        if (!employee.IsActive)
            return KeyFail("This employee is inactive. Activate the employee record first.");

        if (await db.UserAccounts.AnyAsync(a => a.EmployeeId == employeeId))
            return KeyFail("This employee already has an account.");

        string username = $"EMP-{employee.Id:D4}";
        string normalized = Normalize(username);

        if (await db.UserAccounts.AnyAsync(a => a.UsernameNormalized == normalized))
            return KeyFail($"The username {username} is already in use.");

        var account = new UserAccount
        {
            Username = username,
            UsernameNormalized = normalized,
            DisplayName = $"{employee.Firstname} {employee.Lastname}".Trim(),
            Role = AppRole.Employee,
            EmployeeId = employee.Id,
            Status = AccountStatus.PendingActivation,
            CreatedBy = _session.Username
        };

        db.UserAccounts.Add(account);
        await db.SaveChangesAsync();

        var (key, expires) = await CreateKeyAsync(db, account, KeyPurpose.Activation, settings.KeyExpiryMinutes);
        await db.SaveChangesAsync();

        await _audit.LogAsync("account.invited", username, $"Employee {account.DisplayName}.");
        return new KeyIssueResult(true, "", account.Username, account.DisplayName, key, expires, KeyPurpose.Activation);
    }

    public async Task<KeyIssueResult> CreateStaffAccountAsync(StaffAccountRequest request)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemUsers))
            return KeyFail("Only the Super Administrator can create staff accounts.");

        string username = (request.Username ?? "").Trim();
        string displayName = (request.DisplayName ?? "").Trim();

        if (!UsernamePattern.IsMatch(username))
            return KeyFail("The username must be 3 to 30 characters: letters, numbers, dot, dash or underscore.");

        if (displayName.Length == 0)
            return KeyFail("Enter the person's name.");

        if (request.Role is not (AppRole.HrAdmin or AppRole.Supervisor))
            return KeyFail("Choose HR / Payroll Administrator or Department Supervisor.");

        if (!_session.IsSuperAdmin && (int)request.Role <= (int)_session.Role)
            return KeyFail("You can only create accounts with less access than your own.");

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await GetSettingsAsync(db);

        string normalized = Normalize(username);
        if (await db.UserAccounts.AnyAsync(a => a.UsernameNormalized == normalized))
            return KeyFail("That username is already in use.");

        if (request.EmployeeId is int linkedId)
        {
            if (!await db.Employees.AnyAsync(e => e.Id == linkedId))
                return KeyFail("The selected employee was not found.");

            if (await db.UserAccounts.AnyAsync(a => a.EmployeeId == linkedId))
                return KeyFail("That employee already has an account.");
        }

        var account = new UserAccount
        {
            Username = username,
            UsernameNormalized = normalized,
            DisplayName = displayName,
            Role = request.Role,
            EmployeeId = request.EmployeeId,
            Status = AccountStatus.PendingActivation,
            CreatedBy = _session.Username
        };

        db.UserAccounts.Add(account);
        await db.SaveChangesAsync();

        if (request.Role == AppRole.Supervisor)
        {
            List<int> valid = await db.Departments
                .Where(d => request.DepartmentIds.Contains(d.Id))
                .Select(d => d.Id)
                .ToListAsync();

            foreach (int departmentId in valid)
                db.SupervisorDepartments.Add(new SupervisorDepartment { UserAccountId = account.Id, DepartmentId = departmentId });
        }

        var (key, expires) = await CreateKeyAsync(db, account, KeyPurpose.Activation, settings.KeyExpiryMinutes);
        await db.SaveChangesAsync();

        await _audit.LogAsync("account.created", username, $"{RoleInfo.Name(request.Role)}: {displayName}.");
        return new KeyIssueResult(true, "", account.Username, account.DisplayName, key, expires, KeyPurpose.Activation);
    }

    public async Task<KeyIssueResult> IssueKeyAsync(int accountId)
    {
        await _session.EnsureAsync();

        await using var db = await _factory.CreateDbContextAsync();
        SecuritySettings settings = await GetSettingsAsync(db);

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null)
            return KeyFail("Account not found.");

        string? denied = CanManage(account);
        if (denied is not null)
            return KeyFail(denied);

        if (account.Status == AccountStatus.Disabled)
            return KeyFail("This account is disabled. Enable it first.");

        KeyPurpose purpose = account.Status == AccountStatus.PendingActivation
            ? KeyPurpose.Activation
            : KeyPurpose.PasswordReset;

        var (key, expires) = await CreateKeyAsync(db, account, purpose, settings.KeyExpiryMinutes);

        account.FailedLoginCount = 0;
        account.LockoutEnd = null;
        await db.SaveChangesAsync();

        await _audit.LogAsync(purpose == KeyPurpose.Activation ? "key.issued" : "key.reset.issued", account.Username);
        return new KeyIssueResult(true, "", account.Username, account.DisplayName, key, expires, purpose);
    }

    public async Task<string?> RevokeKeysAsync(int accountId)
    {
        await _session.EnsureAsync();

        await using var db = await _factory.CreateDbContextAsync();

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null)
            return "Account not found.";

        string? denied = CanManage(account);
        if (denied is not null)
            return denied;

        var open = await db.AccessKeys
            .Where(k => k.UserAccountId == accountId && k.UsedAt == null && k.RevokedAt == null)
            .ToListAsync();

        foreach (AccessKey key in open)
            key.RevokedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        await _audit.LogAsync("key.revoked.manual", account.Username);
        return null;
    }

    public async Task<string?> SetDisabledAsync(int accountId, bool disabled)
    {
        await _session.EnsureAsync();

        await using var db = await _factory.CreateDbContextAsync();

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null)
            return "Account not found.";

        string? denied = CanManage(account);
        if (denied is not null)
            return denied;

        if (account.Id == _session.AccountId)
            return "You cannot disable your own account.";

        if (account.Role == AppRole.SuperAdmin)
            return "The Super Administrator account cannot be disabled.";

        if (disabled)
        {
            account.Status = AccountStatus.Disabled;
            account.SecurityStamp = NewStamp();

            var open = await db.AccessKeys
                .Where(k => k.UserAccountId == accountId && k.UsedAt == null && k.RevokedAt == null)
                .ToListAsync();

            foreach (AccessKey key in open)
                key.RevokedAt = DateTime.UtcNow;
        }
        else
        {
            if (account.Status != AccountStatus.Disabled)
                return null;

            account.Status = string.IsNullOrEmpty(account.PasswordHash)
                ? AccountStatus.PendingActivation
                : AccountStatus.Active;
            account.FailedLoginCount = 0;
            account.LockoutEnd = null;
            account.SecurityStamp = NewStamp();
        }

        await db.SaveChangesAsync();
        await _audit.LogAsync(disabled ? "account.disabled" : "account.enabled", account.Username);
        return null;
    }

    public async Task<string?> UnlockAsync(int accountId)
    {
        await _session.EnsureAsync();

        await using var db = await _factory.CreateDbContextAsync();

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null)
            return "Account not found.";

        string? denied = CanManage(account);
        if (denied is not null)
            return denied;

        account.FailedLoginCount = 0;
        account.LockoutEnd = null;
        await db.SaveChangesAsync();

        await _audit.LogAsync("account.unlocked", account.Username);
        return null;
    }

    public async Task<string?> ChangeRoleAsync(int accountId, AppRole newRole)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemUsers))
            return "Only the Super Administrator can change roles.";

        if (newRole == AppRole.SuperAdmin)
            return "The Super Administrator role cannot be assigned.";

        await using var db = await _factory.CreateDbContextAsync();

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null)
            return "Account not found.";

        if (account.Role == AppRole.SuperAdmin)
            return "The Super Administrator role cannot be changed.";

        if (!_session.IsSuperAdmin && ((int)account.Role <= (int)_session.Role || (int)newRole <= (int)_session.Role))
            return "You can only manage accounts with less access than your own.";

        if (account.Id == _session.AccountId)
            return "You cannot change your own role.";

        if (newRole == AppRole.Employee && account.EmployeeId is null)
            return "An Employee account must be linked to an employee record.";

        if (account.Role == newRole)
            return null;

        AppRole oldRole = account.Role;
        account.Role = newRole;
        account.SecurityStamp = NewStamp();

        if (newRole != AppRole.Supervisor)
        {
            var assigned = await db.SupervisorDepartments.Where(s => s.UserAccountId == accountId).ToListAsync();
            db.SupervisorDepartments.RemoveRange(assigned);
        }

        await db.SaveChangesAsync();
        await _audit.LogAsync("role.changed", account.Username, $"{RoleInfo.Name(oldRole)} to {RoleInfo.Name(newRole)}.");
        return null;
    }

    public async Task<string?> SetSupervisorDepartmentsAsync(int accountId, IEnumerable<int> departmentIds)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemUsers))
            return "Only the Super Administrator can assign departments.";

        await using var db = await _factory.CreateDbContextAsync();

        UserAccount? account = await db.UserAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
        if (account is null)
            return "Account not found.";

        if (account.Role != AppRole.Supervisor)
            return "Departments can only be assigned to supervisors.";

        if (!_session.IsSuperAdmin && (int)account.Role <= (int)_session.Role)
            return "You can only manage accounts with less access than your own.";

        List<int> wanted = departmentIds.Distinct().ToList();
        List<int> valid = await db.Departments.Where(d => wanted.Contains(d.Id)).Select(d => d.Id).ToListAsync();
        var current = await db.SupervisorDepartments.Where(s => s.UserAccountId == accountId).ToListAsync();

        db.SupervisorDepartments.RemoveRange(current.Where(c => !valid.Contains(c.DepartmentId)));

        foreach (int departmentId in valid.Where(v => !current.Any(c => c.DepartmentId == v)))
            db.SupervisorDepartments.Add(new SupervisorDepartment { UserAccountId = accountId, DepartmentId = departmentId });

        await db.SaveChangesAsync();
        await _audit.LogAsync("departments.assigned", account.Username, $"{valid.Count} department(s).");
        return null;
    }

    public async Task<List<int>> GetSupervisorDepartmentsAsync(int accountId)
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.SystemUsers))
            return new List<int>();

        await using var db = await _factory.CreateDbContextAsync();

        return await db.SupervisorDepartments.AsNoTracking()
            .Where(s => s.UserAccountId == accountId)
            .Select(s => s.DepartmentId)
            .ToListAsync();
    }

    // ===== Listing =====

    public async Task<List<AccountRow>> GetAccountsAsync()
    {
        await _session.EnsureAsync();

        bool all = _session.Can(Permissions.SystemUsers);
        bool employeesOnly = !all && _session.Can(Permissions.AccountsInvite);

        if (!all && !employeesOnly)
            return new List<AccountRow>();

        await using var db = await _factory.CreateDbContextAsync();
        DateTime now = DateTime.UtcNow;

        IQueryable<UserAccount> query = db.UserAccounts.AsNoTracking().Include(a => a.Employee);

        if (employeesOnly)
            query = query.Where(a => a.Role == AppRole.Employee);
        else if (!_session.IsSuperAdmin)
            query = query.Where(a => a.Role != AppRole.SuperAdmin);

        List<UserAccount> accounts = await query.OrderBy(a => a.Role).ThenBy(a => a.DisplayName).ToListAsync();
        List<int> ids = accounts.Select(a => a.Id).ToList();

        List<AccessKey> keys = await db.AccessKeys.AsNoTracking()
            .Where(k => ids.Contains(k.UserAccountId) && k.UsedAt == null && k.RevokedAt == null && k.ExpiresAt > now)
            .ToListAsync();

        return accounts.Select(a =>
        {
            var open = keys.Where(k => k.UserAccountId == a.Id).ToList();

            return new AccountRow(
                a.Id, a.Username, a.DisplayName, a.Role, a.Status, a.EmployeeId,
                a.Employee is null ? null : $"{a.Employee.Lastname}, {a.Employee.Firstname}",
                a.LastLoginAt,
                a.LockoutEnd.HasValue && a.LockoutEnd.Value > now,
                open.Count > 0,
                open.Count > 0 ? open.Max(k => k.ExpiresAt) : null);
        }).ToList();
    }

    public async Task<Dictionary<int, EmployeeAccountInfo>> GetEmployeeAccountsAsync()
    {
        await _session.EnsureAsync();

        if (!_session.Can(Permissions.AccountsInvite))
            return new Dictionary<int, EmployeeAccountInfo>();

        await using var db = await _factory.CreateDbContextAsync();
        DateTime now = DateTime.UtcNow;

        List<UserAccount> accounts = await db.UserAccounts.AsNoTracking()
            .Where(a => a.Role == AppRole.Employee && a.EmployeeId != null)
            .ToListAsync();

        List<int> ids = accounts.Select(a => a.Id).ToList();

        List<AccessKey> keys = await db.AccessKeys.AsNoTracking()
            .Where(k => ids.Contains(k.UserAccountId) && k.UsedAt == null && k.RevokedAt == null && k.ExpiresAt > now)
            .ToListAsync();

        return accounts.ToDictionary(
            a => a.EmployeeId!.Value,
            a =>
            {
                var open = keys.Where(k => k.UserAccountId == a.Id).ToList();

                return new EmployeeAccountInfo(
                    a.Id, a.Username, a.Status,
                    a.LockoutEnd.HasValue && a.LockoutEnd.Value > now,
                    open.Count > 0,
                    open.Count > 0 ? open.Max(k => k.ExpiresAt) : null,
                    a.LastLoginAt);
            });
    }

    public async Task<EmployeeAccountInfo?> GetEmployeeAccountAsync(int employeeId)
    {
        Dictionary<int, EmployeeAccountInfo> all = await GetEmployeeAccountsAsync();
        return all.TryGetValue(employeeId, out EmployeeAccountInfo? info) ? info : null;
    }
}