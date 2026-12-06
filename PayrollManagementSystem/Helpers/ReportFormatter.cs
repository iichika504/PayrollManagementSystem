using System.Globalization;
using PayrollManagementSystem.DTOs;

namespace PayrollManagementSystem.Helpers;

public static class ReportFormatter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static bool IsNumeric(ReportColumnType type) =>
        type is ReportColumnType.Money or ReportColumnType.Number or ReportColumnType.Percent;

    // Text shown on screen, in print and in the PDF.
    public static string Display(object? value, ReportColumnType type)
    {
        switch (value)
        {
            case null:
                return "";
            case decimal d when type == ReportColumnType.Money:
                return d < 0 ? "-₱" + (-d).ToString("N2", Inv) : "₱" + d.ToString("N2", Inv);
            case decimal d when type == ReportColumnType.Percent:
                return (d * 100m).ToString("N1", Inv) + "%";
            case decimal d:
                return d.ToString("N2", Inv);
            case int i:
                return i.ToString("N0", Inv);
            case DateTime dt:
                return dt.ToString("MMM dd, yyyy", Inv);
            default:
                return value.ToString() ?? "";
        }
    }

    // Raw text for CSV: plain numbers with no currency symbol or thousands separator.
    public static string ForCsv(object? value, ReportColumnType type)
    {
        switch (value)
        {
            case null:
                return "";
            case decimal d when type == ReportColumnType.Percent:
                return Display(d, type);
            case decimal d:
                return d.ToString("0.00", Inv);
            case int i:
                return i.ToString(Inv);
            case DateTime dt:
                return dt.ToString("yyyy-MM-dd", Inv);
            default:
                return SafeText(value.ToString() ?? "");
        }
    }

    // Stops spreadsheet programs from treating text as a formula.
    public static string SafeText(string text)
    {
        if (text.Length == 0)
            return text;

        char first = text[0];
        bool risky = first is '=' or '+' or '@' or '\t' or '\r'
                     || (first == '-' && text.Length > 1);

        return risky ? "'" + text : text;
    }
}