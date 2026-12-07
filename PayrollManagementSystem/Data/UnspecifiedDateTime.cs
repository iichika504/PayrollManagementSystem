using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PayrollManagementSystem.Data;

// Stores every DateTime exactly as the app wrote it, with no time-zone conversion.
public static class UnspecifiedDateTime
{
    public static readonly ValueConverter<DateTime, DateTime> Converter = new(
        v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified),
        v => DateTime.SpecifyKind(v, DateTimeKind.Unspecified));

    public static readonly ValueConverter<DateTime?, DateTime?> NullableConverter = new(
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Unspecified) : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Unspecified) : v);
}