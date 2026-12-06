using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MudBlazor;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Helpers;

public static class ThemeFactory
{
    public const string DefaultPrimary = "#4F46E5";
    public const string DefaultSecondary = "#0EA5E9";
    public const string DefaultFont = "Inter";
    public const int DefaultRadius = 12;
    public const int MaxLogoBytes = 200 * 1024;

    public static readonly string[] Fonts =
    {
        "Inter", "Poppins", "Nunito", "Plus Jakarta Sans", "DM Sans",
        "Roboto", "Open Sans", "Lato", "System UI"
    };

    private static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public static string SafeColor(string? value, string fallback) =>
        value is not null && HexColor.IsMatch(value) ? value.ToUpperInvariant() : fallback;

    public static string SafeFont(string? value) =>
        value is not null && Fonts.Contains(value) ? value : DefaultFont;

    public static string FontStack(string font) =>
        font == "System UI"
            ? "system-ui, \"Segoe UI\", -apple-system, sans-serif"
            : $"\"{font}\", \"Segoe UI\", system-ui, -apple-system, sans-serif";

    // Dark text on light colors, white text on dark colors.
    public static string ContrastText(string hex)
    {
        int r = Convert.ToInt32(hex.Substring(1, 2), 16);
        int g = Convert.ToInt32(hex.Substring(3, 2), 16);
        int b = Convert.ToInt32(hex.Substring(5, 2), 16);

        double luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
        return luminance > 0.6 ? "#111827" : "#FFFFFF";
    }

    // Moves a color toward white (target 255) by the given amount.
    private static string Lighten(string hex, double amount)
    {
        int Blend(int channel) => (int)Math.Round(channel + (255 - channel) * amount);

        int r = Convert.ToInt32(hex.Substring(1, 2), 16);
        int g = Convert.ToInt32(hex.Substring(3, 2), 16);
        int b = Convert.ToInt32(hex.Substring(5, 2), 16);

        return $"#{Blend(r):X2}{Blend(g):X2}{Blend(b):X2}";
    }

    public static MudTheme Build(PayrollSettings settings)
    {
        string primary = SafeColor(settings.PrimaryColor, DefaultPrimary);
        string secondary = SafeColor(settings.SecondaryColor, DefaultSecondary);
        int radius = Math.Clamp(settings.BorderRadius, 0, 24);

        // Dark mode needs lighter brand colors to stay readable on dark surfaces.
        string primaryDark = Lighten(primary, 0.22);
        string secondaryDark = Lighten(secondary, 0.22);

        return new MudTheme
        {
            PaletteLight = new PaletteLight
            {
                Primary = primary,
                PrimaryContrastText = ContrastText(primary),
                Secondary = secondary,
                SecondaryContrastText = ContrastText(secondary),
                Background = "#F3F5F9",
                Surface = "#FFFFFF",
                AppbarBackground = "#FFFFFF",
                AppbarText = "#1F2937",
                DrawerBackground = "#FFFFFF",
                DrawerText = "#374151",
                DrawerIcon = "#6B7280"
            },
            PaletteDark = new PaletteDark
            {
                Primary = primaryDark,
                PrimaryContrastText = ContrastText(primaryDark),
                Secondary = secondaryDark,
                SecondaryContrastText = ContrastText(secondaryDark),
                Background = "#0E1015",
                Surface = "#171A21",
                AppbarBackground = "#171A21",
                AppbarText = "#E5E7EB",
                DrawerBackground = "#171A21",
                DrawerText = "#CBD5E1",
                DrawerIcon = "#94A3B8"
            },
            LayoutProperties = new LayoutProperties
            {
                DefaultBorderRadius = $"{radius}px"
            }
        };
    }

    // ===== Logo helpers =====

    // Decides the image type from the file's first bytes, not from its name or what the browser claims.
    public static string? DetectImageType(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return "image/png";

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return "image/jpeg";

        if (bytes.Length >= 12
            && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
            return "image/webp";

        return null;
    }

    // Reads a stored data URL (data:image/png;base64,....) back into bytes.
    public static bool TryDecodeDataUrl(string? dataUrl, out byte[] bytes, out string contentType)
    {
        bytes = Array.Empty<byte>();
        contentType = "";

        if (string.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith("data:image/", StringComparison.Ordinal))
            return false;

        int comma = dataUrl.IndexOf(',');
        if (comma < 0)
            return false;

        string header = dataUrl.Substring(5, comma - 5);
        if (!header.EndsWith(";base64", StringComparison.Ordinal))
            return false;

        string type = header.Substring(0, header.Length - 7);
        if (type is not ("image/png" or "image/jpeg" or "image/webp"))
            return false;

        try
        {
            bytes = Convert.FromBase64String(dataUrl.Substring(comma + 1));
        }
        catch (FormatException)
        {
            return false;
        }

        contentType = type;
        return bytes.Length > 0;
    }

    // A short fingerprint, so the browser fetches the logo again whenever it changes.
    public static string LogoVersion(string dataUrl)
    {
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(dataUrl));
        return Convert.ToHexString(hash).Substring(0, 10);
    }
}