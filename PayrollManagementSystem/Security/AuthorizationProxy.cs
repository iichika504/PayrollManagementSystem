using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using PayrollManagementSystem.Services;

namespace PayrollManagementSystem.Security;

// Wraps a service, checks the signed-in user's permission before every call, and audits changes.
public class AuthorizationProxy<T> : DispatchProxy where T : class
{
    private static readonly string[] WritePrefixes =
        { "Add", "Update", "Delete", "Save", "Change", "Create", "Compute", "Finalize", "Reopen", "Mark", "Set", "Clear", "Generate" };

    private T _inner = default!;
    private UserSession _session = default!;
    private IAuditService _audit = default!;
    private string _name = "";
    private IReadOnlyDictionary<string, string[]> _rules = default!;

    public static T Wrap(T inner, UserSession session, IAuditService audit, string name,
        IReadOnlyDictionary<string, string[]> rules)
    {
        T proxy = DispatchProxy.Create<T, AuthorizationProxy<T>>();
        var typed = (AuthorizationProxy<T>)(object)proxy;

        typed._inner = inner;
        typed._session = session;
        typed._audit = audit;
        typed._name = name;
        typed._rules = rules;

        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            throw new InvalidOperationException("No method to invoke.");

        _rules.TryGetValue(targetMethod.Name, out string[]? required);
        Type returnType = targetMethod.ReturnType;

        if (returnType == typeof(Task))
            return InvokeAsync(targetMethod, args, required);

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            MethodInfo generic = typeof(AuthorizationProxy<T>)
                .GetMethod(nameof(InvokeAsyncOf), BindingFlags.Instance | BindingFlags.NonPublic)!
                .MakeGenericMethod(returnType.GetGenericArguments()[0]);

            return generic.Invoke(this, new object?[] { targetMethod, args, required });
        }

        if (required is not null && required.Length == 0)
            return Forward(targetMethod, args);

        throw new UnauthorizedAccessException($"The action {targetMethod.Name} is blocked.");
    }

    private async Task InvokeAsync(MethodInfo method, object?[]? args, string[]? required)
    {
        string? denied = await CheckAsync(method.Name, required);
        if (denied is not null)
            throw new UnauthorizedAccessException(denied);

        await (Task)Forward(method, args)!;

        if (IsWrite(method.Name))
            await LogAsync(method, args);
    }

    private async Task<TResult> InvokeAsyncOf<TResult>(MethodInfo method, object?[]? args, string[]? required)
    {
        string? denied = await CheckAsync(method.Name, required);

        if (denied is not null)
        {
            // Methods that report problems as text show the message. All others raise an error.
            if (typeof(TResult) == typeof(string))
                return (TResult)(object)denied;

            throw new UnauthorizedAccessException(denied);
        }

        TResult result = await (Task<TResult>)Forward(method, args)!;

        // A text result means the action was refused, and a false result means nothing happened.
        bool failed = result is string || (result is bool ok && !ok);

        if (!failed && IsWrite(method.Name))
            await LogAsync(method, args);

        return result;
    }

    private async Task<string?> CheckAsync(string method, string[]? required)
    {
        if (required is null)
            return $"The action \"{method}\" has no access rule and is blocked.";

        if (required.Length == 0)
            return null;

        await _session.EnsureAsync();

        if (!_session.IsAuthenticated)
            return "Please sign in.";

        foreach (string permission in required)
        {
            if (_session.Can(permission))
                return null;
        }

        return "You do not have permission to do this.";
    }

    private static bool IsWrite(string method) =>
        WritePrefixes.Any(prefix => method.StartsWith(prefix, StringComparison.Ordinal));

    private async Task LogAsync(MethodInfo method, object?[]? args)
    {
        try
        {
            string name = method.Name.EndsWith("Async", StringComparison.Ordinal)
                ? method.Name.Substring(0, method.Name.Length - 5)
                : method.Name;

            await _audit.LogAsync($"{_name}.{name}".ToLowerInvariant(), _name, Describe(method, args));
        }
        catch (Exception)
        {
            // Logging must never stop the real work.
        }
    }

    // Records only ids, numbers, dates and choices, never free text.
    private static string Describe(MethodInfo method, object?[]? args)
    {
        if (args is null || args.Length == 0)
            return "";

        ParameterInfo[] parameters = method.GetParameters();
        var parts = new List<string>();

        for (int i = 0; i < args.Length && i < parameters.Length; i++)
        {
            object? value = args[i];

            if (value is DateTime date)
                parts.Add($"{parameters[i].Name}={date:yyyy-MM-dd}");
            else if (value is decimal money)
                parts.Add($"{parameters[i].Name}={money.ToString(CultureInfo.InvariantCulture)}");
            else if (value is int or long or bool or Enum)
                parts.Add($"{parameters[i].Name}={value}");
            else if (value is not null and not string)
            {
                object? id = value.GetType().GetProperty("Id")?.GetValue(value);

                if (id is int number)
                    parts.Add($"{parameters[i].Name}.Id={number}");
            }
        }

        return string.Join(", ", parts);
    }

    private object? Forward(MethodInfo method, object?[]? args)
    {
        try
        {
            return method.Invoke(_inner, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}

public static class SecuredServiceExtensions
{
    public static IServiceCollection AddSecured<TInterface, TImplementation>(
        this IServiceCollection services, IReadOnlyDictionary<string, string[]> rules)
        where TInterface : class
        where TImplementation : class, TInterface
    {
        services.AddScoped<TImplementation>();

        // "IPayrollService" is recorded in the audit log as "payroll".
        string name = typeof(TInterface).Name.TrimStart('I');
        if (name.EndsWith("Service", StringComparison.Ordinal))
            name = name.Substring(0, name.Length - 7);

        services.AddScoped<TInterface>(sp =>
            AuthorizationProxy<TInterface>.Wrap(
                sp.GetRequiredService<TImplementation>(),
                sp.GetRequiredService<UserSession>(),
                sp.GetRequiredService<IAuditService>(),
                name,
                rules));

        return services;
    }
}

public static class ServiceRules
{
    private static readonly string[] Open = Array.Empty<string>();

    public static readonly IReadOnlyDictionary<string, string[]> Employees = new Dictionary<string, string[]>
    {
        ["GetAllAsync"] = new[] { Permissions.EmployeesView, Permissions.DashboardView, Permissions.AttendanceView,
            Permissions.AttendanceManage, Permissions.ContributionsView, Permissions.ReportsView,
            Permissions.AccountsInvite, Permissions.SystemUsers },
        ["GetByIdAsync"] = new[] { Permissions.EmployeesView, Permissions.EmployeesManage },
        ["AddAsync"] = new[] { Permissions.EmployeesManage },
        ["UpdateAsync"] = new[] { Permissions.EmployeesManage },
        ["DeleteAsync"] = new[] { Permissions.EmployeesManage }
    };

    public static readonly IReadOnlyDictionary<string, string[]> Departments = new Dictionary<string, string[]>
    {
        ["GetAllAsync"] = new[] { Permissions.DepartmentsView, Permissions.EmployeesView, Permissions.EmployeesManage,
            Permissions.ReportsView, Permissions.AttendanceView, Permissions.SystemUsers },
        ["AddAsync"] = new[] { Permissions.DepartmentsManage },
        ["UpdateAsync"] = new[] { Permissions.DepartmentsManage },
        ["DeleteAsync"] = new[] { Permissions.DepartmentsManage }
    };

    public static readonly IReadOnlyDictionary<string, string[]> Attendance = new Dictionary<string, string[]>
    {
        ["GetByDateAsync"] = new[] { Permissions.AttendanceView },
        ["SaveAsync"] = new[] { Permissions.AttendanceManage },
        ["DeleteAsync"] = new[] { Permissions.AttendanceManage }
    };

    public static readonly IReadOnlyDictionary<string, string[]> Settings = new Dictionary<string, string[]>
    {
        ["GetAsync"] = Open,
        ["SaveAsync"] = new[] { Permissions.SettingsPayroll },
        ["SaveBrandingAsync"] = new[] { Permissions.SettingsAppearance },
        ["SaveLogoAsync"] = new[] { Permissions.SettingsAppearance },
        ["ClearLogoAsync"] = new[] { Permissions.SettingsAppearance }
    };

    public static readonly IReadOnlyDictionary<string, string[]> Salary = new Dictionary<string, string[]>
    {
        ["GetByEmployeeAsync"] = new[] { Permissions.SalaryManage },
        ["ChangeSalaryAsync"] = new[] { Permissions.SalaryManage },
        ["GetRateAsOfAsync"] = new[] { Permissions.SalaryManage, Permissions.PayrollProcess },
        ["SyncCurrentRatesAsync"] = new[] { Permissions.EmployeesView, Permissions.ContributionsView,
            Permissions.SalaryManage, Permissions.PayrollView }
    };

    public static readonly IReadOnlyDictionary<string, string[]> PayItems = new Dictionary<string, string[]>
    {
        ["GetTypesAsync"] = new[] { Permissions.PayItemsManage },
        ["SaveTypeAsync"] = new[] { Permissions.PayItemsManage },
        ["DeleteTypeAsync"] = new[] { Permissions.PayItemsManage },
        ["GetForEmployeeAsync"] = new[] { Permissions.PayItemsManage },
        ["SaveAssignmentAsync"] = new[] { Permissions.PayItemsManage },
        ["DeleteAssignmentAsync"] = new[] { Permissions.PayItemsManage }
    };

    public static readonly IReadOnlyDictionary<string, string[]> Payroll = new Dictionary<string, string[]>
    {
        ["GetRunsAsync"] = new[] { Permissions.PayrollView, Permissions.DashboardView },
        ["GetFinalizedRunsAsync"] = new[] { Permissions.PayslipsView, Permissions.ReportsView, Permissions.PayrollView },
        ["GetRunAsync"] = new[] { Permissions.PayrollView, Permissions.PayslipsView },
        ["GetPayslipsAsync"] = new[] { Permissions.PayrollView, Permissions.PayslipsView },
        ["GetPayslipAsync"] = new[] { Permissions.PayslipsView, Permissions.PayrollView },
        ["GetAttentionAsync"] = new[] { Permissions.PayrollView, Permissions.DashboardView },
        ["CreateRunAsync"] = new[] { Permissions.PayrollProcess },
        ["ComputeAsync"] = new[] { Permissions.PayrollProcess },
        ["FinalizeAsync"] = new[] { Permissions.PayrollProcess },
        ["ReopenAsync"] = new[] { Permissions.PayrollProcess },
        ["DeleteRunAsync"] = new[] { Permissions.PayrollProcess },
        ["MarkPaidAsync"] = new[] { Permissions.PayrollPay },
        ["MarkUnpaidAsync"] = new[] { Permissions.PayrollPay }
    };

    public static readonly IReadOnlyDictionary<string, string[]> Reports = new Dictionary<string, string[]>
    {
        ["GenerateAsync"] = new[] { Permissions.ReportsView }
    };
}