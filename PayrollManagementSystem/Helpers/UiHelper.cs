namespace PayrollManagementSystem.Helpers;

public static class UiHelper
{
    public static string Initials(string? first, string? last)
    {
        string a = string.IsNullOrWhiteSpace(first) ? "" : char.ToUpperInvariant(first.Trim()[0]).ToString();
        string b = string.IsNullOrWhiteSpace(last) ? "" : char.ToUpperInvariant(last.Trim()[0]).ToString();
        string text = a + b;

        return text.Length == 0 ? "?" : text;
    }

    // A stable color per person, so the same employee always gets the same avatar.
    public static string AvatarStyle(string? seed)
    {
        uint hash = 2166136261;

        foreach (char c in seed ?? "")
            hash = unchecked((hash ^ c) * 16777619);

        int hue = (int)(hash % 360);
        return $"background-color: hsl({hue}, 58%, 40%); color: #ffffff; font-weight: 600;";
    }
}