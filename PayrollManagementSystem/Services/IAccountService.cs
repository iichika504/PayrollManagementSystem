using System.Security.Claims;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public sealed record LoginResult(bool Success, UserAccount? Account, string Error);

public sealed record RedeemResult(bool Success, string Error, string Username);

public sealed record KeyIssueResult(
    bool Success,
    string Error,
    string Username,
    string DisplayName,
    string Key,
    DateTime ExpiresAt,
    KeyPurpose Purpose);

public sealed class StaffAccountRequest
{
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public AppRole Role { get; set; } = AppRole.HrAdmin;
    public int? EmployeeId { get; set; }
    public List<int> DepartmentIds { get; set; } = new();
}

public sealed record AccountRow(
    int Id,
    string Username,
    string DisplayName,
    AppRole Role,
    AccountStatus Status,
    int? EmployeeId,
    string? EmployeeName,
    DateTime? LastLoginAt,
    bool IsLocked,
    bool HasOpenKey,
    DateTime? KeyExpiresAt);

public sealed record EmployeeAccountInfo(
    int AccountId,
    string Username,
    AccountStatus Status,
    bool IsLocked,
    bool HasOpenKey,
    DateTime? KeyExpiresAt,
    DateTime? LastLoginAt);

public interface IAccountService
{
    // Sign-in (used before anyone is signed in)
    Task<LoginResult> ValidateLoginAsync(string username, string password, string? ip);
    ClaimsPrincipal CreatePrincipal(UserAccount account);
    Task<RedeemResult> RedeemKeyAsync(string username, string key, string newPassword, string? ip);
    Task<int> GetSessionHoursAsync();
    Task<int> GetMinPasswordLengthAsync();

    // Signed-in user
    Task<string?> ChangePasswordAsync(string currentPassword, string newPassword);

    // HR and administrators
    Task<KeyIssueResult> InviteEmployeeAsync(int employeeId);
    Task<KeyIssueResult> CreateStaffAccountAsync(StaffAccountRequest request);
    Task<KeyIssueResult> IssueKeyAsync(int accountId);
    Task<string?> RevokeKeysAsync(int accountId);
    Task<string?> SetDisabledAsync(int accountId, bool disabled);
    Task<string?> UnlockAsync(int accountId);
    Task<string?> ChangeRoleAsync(int accountId, AppRole newRole);
    Task<string?> SetSupervisorDepartmentsAsync(int accountId, IEnumerable<int> departmentIds);
    Task<List<int>> GetSupervisorDepartmentsAsync(int accountId);

    Task<List<AccountRow>> GetAccountsAsync();
    Task<Dictionary<int, EmployeeAccountInfo>> GetEmployeeAccountsAsync();
    Task<EmployeeAccountInfo?> GetEmployeeAccountAsync(int employeeId);
}