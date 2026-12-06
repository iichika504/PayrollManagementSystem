using Microsoft.JSInterop;
using PayrollManagementSystem.Helpers;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public enum ThemeMode
{
    Light = 0,
    Dark = 1,
    Auto = 2
}

public enum UiDensity
{
    Comfortable,
    Compact
}

// One instance per user session. Holds the live company look and the signed-in user's preferences,
// and tells the layout whenever something changes.
public class AppearanceState
{
    private readonly IPayrollSettingsService _settings;
    private readonly IPreferenceService _preferences;
    private readonly IJSRuntime _js;

    public AppearanceState(IPayrollSettingsService settings, IPreferenceService preferences, IJSRuntime js)
    {
        _settings = settings;
        _preferences = preferences;
        _js = js;
    }

    public event Action? Changed;

    // Company-wide look, stored in the database.
    public PayrollSettings Branding { get; private set; } = new();
    public bool HasLogo { get; private set; }
    public string LogoVersion { get; private set; } = "0";

    // Per-account preferences, stored in the database.
    public ThemeMode Mode { get; private set; } = ThemeMode.Light;
    public UiDensity Density { get; private set; } = UiDensity.Comfortable;
    public bool Animations { get; private set; } = true;
    public bool SidebarCollapsed { get; private set; }
    public bool IsDark { get; private set; }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // A listener that is already gone (for example, during shutdown) must never break anything.
        }
    }

    private void ApplyLogo(string? dataUrl)
    {
        HasLogo = !string.IsNullOrEmpty(dataUrl)
                  && dataUrl.StartsWith("data:image/", StringComparison.Ordinal);

        LogoVersion = HasLogo ? ThemeFactory.LogoVersion(dataUrl!) : "0";
    }

    // ===== Company-wide look =====

    public async Task LoadBrandingAsync()
    {
        try
        {
            PayrollSettings loaded = await _settings.GetAsync();
            Branding = loaded;
            ApplyLogo(loaded.LogoDataUrl);
        }
        catch (Exception)
        {
            // Keep whatever we had. The look of the app must never stop it from loading.
        }

        RaiseChanged();
    }

    // Updates only the logo, so unsaved color changes stay visible.
    public async Task RefreshLogoAsync()
    {
        try
        {
            PayrollSettings latest = await _settings.GetAsync();
            ApplyLogo(latest.LogoDataUrl);
        }
        catch (Exception)
        {
        }

        RaiseChanged();
    }

    // Shows unsaved changes across the whole app.
    public void PreviewBranding(PayrollSettings branding)
    {
        Branding = branding;
        RaiseChanged();
    }

    // ===== Preferences saved on the account =====

    // Database only, so it is safe to call before the first render.
    public async Task LoadPreferencesAsync()
    {
        try
        {
            UserPreferences? saved = await _preferences.LoadAsync();

            if (saved is not null)
            {
                Mode = saved.Theme switch
                {
                    1 => ThemeMode.Dark,
                    2 => ThemeMode.Auto,
                    _ => ThemeMode.Light
                };

                Density = saved.Compact ? UiDensity.Compact : UiDensity.Comfortable;
                Animations = !saved.ReduceMotion;
                SidebarCollapsed = saved.SidebarCollapsed;
            }
        }
        catch (Exception)
        {
            // The defaults stay in place if the preferences cannot be read.
        }

        // "Auto" is resolved in the browser after the first render.
        IsDark = Mode == ThemeMode.Dark;
        RaiseChanged();
    }

    // Browser work (page classes and the "Auto" theme). Call after the first render.
    public async Task ApplyClientAsync()
    {
        try
        {
            await ApplyClassesAsync();

            if (Mode == ThemeMode.Auto)
            {
                await ResolveDarkAsync();
                RaiseChanged();
            }
        }
        catch (Exception)
        {
        }
    }

    public async Task SetModeAsync(ThemeMode mode)
    {
        Mode = mode;
        await ResolveDarkAsync();
        RaiseChanged();
        await PersistAsync();
    }

    public async Task SetDensityAsync(UiDensity density)
    {
        Density = density;
        await ApplyClassesAsync();
        RaiseChanged();
        await PersistAsync();
    }

    public async Task SetAnimationsAsync(bool enabled)
    {
        Animations = enabled;
        await ApplyClassesAsync();
        RaiseChanged();
        await PersistAsync();
    }

    public async Task SetSidebarCollapsedAsync(bool collapsed)
    {
        SidebarCollapsed = collapsed;
        RaiseChanged();
        await PersistAsync();
    }

    private async Task PersistAsync()
    {
        try
        {
            await _preferences.SaveAsync(new UserPreferences(
                (int)Mode, Density == UiDensity.Compact, !Animations, SidebarCollapsed));
        }
        catch (Exception)
        {
            // The change still applies for this session even if it could not be saved.
        }
    }

    private async Task ResolveDarkAsync()
    {
        bool systemDark = false;

        if (Mode == ThemeMode.Auto)
        {
            try
            {
                systemDark = await _js.InvokeAsync<bool>("payrollUi.prefersDark");
            }
            catch (Exception)
            {
                systemDark = false;
            }
        }

        IsDark = Mode == ThemeMode.Dark || (Mode == ThemeMode.Auto && systemDark);
    }

    private async Task ApplyClassesAsync()
    {
        try
        {
            await _js.InvokeVoidAsync("payrollUi.setClass", "density-compact", Density == UiDensity.Compact);
            await _js.InvokeVoidAsync("payrollUi.setClass", "no-motion", !Animations);
        }
        catch (Exception)
        {
        }
    }
}