using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class PayrollSettingsService : IPayrollSettingsService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public PayrollSettingsService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    // There is only ever one settings row. Create it with defaults on first use.
    public async Task<PayrollSettings> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();

        var settings = await db.PayrollSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (settings is not null)
            return settings;

        var created = new PayrollSettings();
        db.PayrollSettings.Add(created);
        await db.SaveChangesAsync();
        return created;
    }

    // Pay rules and company address. Branding fields and the logo are not touched here.
    public async Task SaveAsync(PayrollSettings settings)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var existing = await db.PayrollSettings.FirstAsync(s => s.Id == settings.Id);
        existing.CompanyName = (settings.CompanyName ?? "").Trim();
        existing.CompanyAddress = (settings.CompanyAddress ?? "").Trim();
        existing.PayFrequency = settings.PayFrequency;
        existing.MonthlyPaidFactor = settings.MonthlyPaidFactor;
        existing.DailyPaidFactor = settings.DailyPaidFactor;
        existing.HoursPerDay = settings.HoursPerDay;
        existing.WorkStartTime = settings.WorkStartTime;
        existing.LateGraceMinutes = settings.LateGraceMinutes;
        existing.ContributionSchedule = settings.ContributionSchedule;
        existing.OvertimeMultiplier = Math.Clamp(settings.OvertimeMultiplier, 1m, 3m);

        await db.SaveChangesAsync();
    }

    // Company name, colors, font and roundness. The logo and pay rules are not touched here.
    public async Task SaveBrandingAsync(PayrollSettings settings)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var existing = await db.PayrollSettings.FirstAsync(s => s.Id == settings.Id);
        existing.CompanyName = (settings.CompanyName ?? "").Trim();
        existing.PrimaryColor = ThemeFactory.SafeColor(settings.PrimaryColor, ThemeFactory.DefaultPrimary);
        existing.SecondaryColor = ThemeFactory.SafeColor(settings.SecondaryColor, ThemeFactory.DefaultSecondary);
        existing.FontFamily = ThemeFactory.SafeFont(settings.FontFamily);
        existing.BorderRadius = Math.Clamp(settings.BorderRadius, 0, 24);

        existing.FontScale = Math.Clamp(settings.FontScale, 90, 120);
        existing.CardStyle = Math.Clamp(settings.CardStyle, 0, 2);
        existing.SidebarStyle = Math.Clamp(settings.SidebarStyle, 0, 1);

        string loginMessage = (settings.LoginMessage ?? "").Trim();
        existing.LoginMessage = loginMessage.Length > 150 ? loginMessage.Substring(0, 150) : loginMessage;

        await db.SaveChangesAsync();
    }

    // Returns null when saved, or an error message.
    public async Task<string?> SaveLogoAsync(byte[] imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0)
            return "The image is empty.";

        if (imageBytes.Length > ThemeFactory.MaxLogoBytes)
            return "The logo must be 200 KB or smaller.";

        string? type = ThemeFactory.DetectImageType(imageBytes);
        if (type is null)
            return "Please choose a PNG, JPG or WebP image.";

        await using var db = await _factory.CreateDbContextAsync();

        var existing = await db.PayrollSettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (existing is null)
        {
            existing = new PayrollSettings();
            db.PayrollSettings.Add(existing);
        }

        existing.LogoDataUrl = $"data:{type};base64,{Convert.ToBase64String(imageBytes)}";

        await db.SaveChangesAsync();
        return null;
    }

    public async Task ClearLogoAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();

        var existing = await db.PayrollSettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (existing is null)
            return;

        existing.LogoDataUrl = "";
        await db.SaveChangesAsync();
    }
}