using System.Globalization;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>Invariant text encodings used by the SQLite schema (decimals and dates are stored as TEXT).</summary>
internal static class StorageFormat
{
    public static decimal ParseDecimal(string value) =>
        decimal.Parse(value, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    public static decimal? ParseNullableDecimal(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : ParseDecimal(value);

    public static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string? Format(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    public static DateOnly ParseDate(string value) => DateOnly.Parse(value, CultureInfo.InvariantCulture);

    public static DateOnly? ParseNullableDate(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : ParseDate(value);

    public static string Format(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? Format(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Timestamp(TimeProvider clock) => clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
}