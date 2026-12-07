using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using PayrollManagementSystem.Components;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;
using PayrollManagementSystem.Security;
using PayrollManagementSystem.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMudServices();

string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("The connection string \"DefaultConnection\" is missing. Check appsettings.json and the user secrets.");

builder.Services.AddDbContextFactory<ApplicationDbContext>(options =>
    options
        .UseNpgsql(connectionString)
        .UseSnakeCaseNamingConvention());

// ===== Authentication =====
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/account/login";
        options.AccessDeniedPath = "/account/login";
        options.Cookie.Name = "payroll.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.SlidingExpiration = false;

        // Every request is checked against the account, so disabling an account or changing
        // its password ends existing sessions straight away.
        options.Events.OnValidatePrincipal = async context =>
        {
            var validator = context.HttpContext.RequestServices.GetRequiredService<SessionValidator>();

            if (context.Principal is null || !await validator.IsValidAsync(context.Principal))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, AppAuthenticationStateProvider>();

// ===== Slows down password and key guessing (per computer address) =====
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        bool sensitive = HttpMethods.IsPost(context.Request.Method)
            && (context.Request.Path.StartsWithSegments("/account/login")
                || context.Request.Path.StartsWithSegments("/account/activate"));

        if (!sensitive)
            return RateLimitPartition.GetNoLimiter("open");

        string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(5),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "text/plain";
        await context.HttpContext.Response.WriteAsync("Too many attempts. Please wait a few minutes and try again.", token);
    };
});

// ===== Security core =====
builder.Services.AddSingleton<IPermissionService, PermissionService>();
builder.Services.AddSingleton<SessionValidator>();
builder.Services.AddSingleton<AccessBootstrapper>();
builder.Services.AddScoped<UserSession>();
builder.Services.AddScoped<PermissionGuard>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IPreferenceService, PreferenceService>();
builder.Services.AddScoped<ISecuritySettingsService, SecuritySettingsService>();
builder.Services.AddScoped<IAccessAdminService, AccessAdminService>();
builder.Services.AddScoped<IBackupService, BackupService>();
builder.Services.AddScoped<ITeamService, TeamService>();
builder.Services.AddScoped<IMyPortalService, MyPortalService>();


// ===== Business services, each wrapped by its permission rules =====
builder.Services.AddSecured<IEmployeeService, EmployeeService>(ServiceRules.Employees);
builder.Services.AddSecured<IDepartmentService, DepartmentService>(ServiceRules.Departments);
builder.Services.AddSecured<IAttendanceService, AttendanceService>(ServiceRules.Attendance);
builder.Services.AddSecured<IPayrollSettingsService, PayrollSettingsService>(ServiceRules.Settings);
builder.Services.AddSecured<ISalaryHistoryService, SalaryHistoryService>(ServiceRules.Salary);
builder.Services.AddSecured<IPayItemService, PayItemService>(ServiceRules.PayItems);
builder.Services.AddSecured<IPayrollService, PayrollService>(ServiceRules.Payroll);
builder.Services.AddSecured<IReportService, ReportService>(ServiceRules.Reports);

builder.Services.AddSingleton<PgBackupTool>();
builder.Services.AddScoped<AppearanceState>();

builder.Services.AddSingleton<SystemState>();
builder.Services.AddScoped<ILeaveService, LeaveService>();
builder.Services.AddScoped<ICorrectionService, CorrectionService>();
builder.Services.AddScoped<IDocumentService, DocumentService>();
builder.Services.AddScoped<IOvertimeService, OvertimeService>();
builder.Services.AddScoped<IControlService, ControlService>();
builder.Services.AddHostedService<BackupWorker>();

var app = builder.Build();

// Apply pending migrations, then seed access control and the Super Administrator.
// Prepare the database safely: back it up before any upgrade, keep write-ahead logging on,
// and run a quick health check. If the upgrade fails the app stops and the backup is kept.
// Connect, take a safety backup before any upgrade, then apply pending migrations.
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    var tool = app.Services.GetRequiredService<PgBackupTool>();
    await using var db = await factory.CreateDbContextAsync();

    try
    {
        if (!await db.Database.CanConnectAsync())
            throw new InvalidOperationException("Cannot connect to PostgreSQL. Check that the server is running, that the database exists, and the connection string.");

        bool hasData = (await db.Database.GetAppliedMigrationsAsync()).Any();
        bool upgradePending = (await db.Database.GetPendingMigrationsAsync()).Any();

        if (hasData && upgradePending)
        {
            string name = $"payroll-pre-{DateTime.Now:yyyyMMdd-HHmmss}.dump";
            string? error = await tool.DumpAsync(name);

            if (error is null)
                logger.LogWarning("The database was backed up to {Name} before the upgrade.", name);
            else if (app.Configuration.GetValue<bool>("Backup:RequireBeforeUpgrade", true))
                throw new InvalidOperationException("The upgrade was stopped because the safety backup failed: " + error);
            else
                logger.LogError("The safety backup failed ({Error}). Continuing without it.", error);
        }

        await db.Database.MigrateAsync();
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "The database could not be prepared.");
        throw;
    }
}

await app.Services.GetRequiredService<AccessBootstrapper>().RunAsync();

await DefaultData.EnsureAsync(app.Services.GetRequiredService<IDbContextFactory<ApplicationDbContext>>());
await app.Services.GetRequiredService<SystemState>().LoadAsync();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();

// ===== Safer browser behavior =====
app.Use(async (context, next) =>
{
    IHeaderDictionary headers = context.Response.Headers;

    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "same-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    headers["Content-Security-Policy"] = "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    // Pages are never kept by the browser, so the Back button cannot reopen a page after sign-out.
    if (context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        headers["Cache-Control"] = "no-store";

    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// ===== Gate: sign-in required everywhere except the sign-in pages and public files =====
app.Use(async (context, next) =>
{
    string path = context.Request.Path.Value ?? "/";
    bool signedIn = context.User.Identity?.IsAuthenticated == true;

    if (signedIn && HttpMethods.IsGet(context.Request.Method))
    {
        // Already signed in: skip the sign-in page, and send users without a dashboard to their own home page.
        if (path.Equals("/account/login", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Redirect(HomeFor(context));
            return;
        }

        if (path == "/")
        {
            string home = HomeFor(context);

            if (home != "/")
            {
                context.Response.Redirect(home);
                return;
            }
        }
    }

    bool open =
        signedIn
        || path.StartsWith("/account", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/error", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/branding", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/_framework", StringComparison.Ordinal)
        || path.StartsWith("/_content", StringComparison.Ordinal)
        || path.StartsWith("/_blazor", StringComparison.Ordinal)
        || Path.HasExtension(path);

    if (open)
    {
        await next();
        return;
    }

    string target = context.Request.Path + context.Request.QueryString;
    context.Response.Redirect("/account/login?returnUrl=" + Uri.EscapeDataString(target));
});

app.UseAntiforgery();

app.MapStaticAssets();

app.MapPost("/account/logout", async (HttpContext http, IAuditService audit) =>
{
    string name = http.User.Identity?.Name ?? "";
    int.TryParse(http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int id);

    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    await audit.LogAsAsync(name, id == 0 ? null : id, "logout", name, "", http.Connection.RemoteIpAddress?.ToString());

    return Results.Redirect("/account/login");
}).DisableAntiforgery();

// The company logo is served as a normal image. It is public so the sign-in page can show it.
app.MapGet("/branding/logo", async (HttpContext http, IPayrollSettingsService settings) =>
{
    PayrollSettings current = await settings.GetAsync();

    if (!ThemeFactory.TryDecodeDataUrl(current.LogoDataUrl, out byte[] bytes, out string contentType))
        return Results.NotFound();

    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    http.Response.Headers.CacheControl = "private, max-age=86400";

    return Results.File(bytes, contentType);
});

// Backup downloads: Super Administrator only.
app.MapGet("/admin/backups/{name}", async (
    HttpContext http, string name, SessionValidator validator, IPermissionService permissions, PgBackupTool tool) =>
{
    bool allowed = await validator.IsValidAsync(http.User)
        && Enum.TryParse(http.User.FindFirst(ClaimTypes.Role)?.Value, out AppRole role)
        && permissions.IsGranted(role, Permissions.SystemDatabase);

    if (!allowed)
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    if (!BackupService.IsValidName(name))
        return Results.NotFound();

    string path = Path.Combine(tool.Folder, name);

    return File.Exists(path)
        ? Results.File(path, "application/octet-stream", name)
        : Results.NotFound();
});

app.MapGet("/documents/download/{id:int}", async (
    HttpContext http, int id, SessionValidator validator, IPermissionService permissions,
    IAuditService audit, IDbContextFactory<ApplicationDbContext> factory) =>
{
    if (!await validator.IsValidAsync(http.User)
        || !Enum.TryParse(http.User.FindFirst(ClaimTypes.Role)?.Value, out AppRole role))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    int? employeeId = int.TryParse(http.User.FindFirst("employee_id")?.Value, out int linked) ? linked : null;
    bool manage = permissions.IsGranted(role, Permissions.DocumentsManage);
    bool mine = permissions.IsGranted(role, Permissions.MyDocuments);

    if (!manage && !mine)
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    await using var db = await factory.CreateDbContextAsync();
    CompanyDocument? document = await db.CompanyDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);

    bool allowed = document is not null
        && (manage || (document.IsActive && (document.EmployeeId == null || document.EmployeeId == employeeId)));

    if (!allowed || document is null)
        return Results.NotFound();

    int.TryParse(http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out int accountId);
    await audit.LogAsAsync(http.User.Identity?.Name ?? "", accountId == 0 ? null : accountId,
        "document.downloaded", document.Title, document.FileName, http.Connection.RemoteIpAddress?.ToString());

    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    return Results.File(document.Data, document.ContentType, document.FileName);
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

// The first page the signed-in user is allowed to open.
static string HomeFor(HttpContext context)
{
    if (!Enum.TryParse(context.User.FindFirst(ClaimTypes.Role)?.Value, out AppRole role))
        return "/profile";

    var permissions = context.RequestServices.GetRequiredService<IPermissionService>();
    return HomePaths.Resolve(permission => permissions.IsGranted(role, permission));
}