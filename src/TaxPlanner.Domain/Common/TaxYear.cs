using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TaxPlanner.Domain.Common;

/// <summary>
/// Indian financial/tax year running 1 April to 31 March, written as "2026-27".
/// </summary>
public readonly record struct TaxYear : IComparable<TaxYear>
{
    private const int MinStartYear = 2000;
    private const int MaxStartYear = 2200;

    private TaxYear(int startYear) => StartYear = startYear;

    public int StartYear { get; }

    public DateOnly StartDate => new(StartYear, 4, 1);

    public DateOnly EndDate => new(StartYear + 1, 3, 31);

    /// <summary>The 12 (Year, Month) pairs from April through March.</summary>
    public (int Year, int Month)[] Months
    {
        get
        {
            var months = new (int, int)[12];
            for (var i = 0; i < 12; i++)
            {
                var month = ((3 + i) % 12) + 1;
                months[i] = (month >= 4 ? StartYear : StartYear + 1, month);
            }
            return months;
        }
    }

    public static TaxYear FromStartYear(int startYear) =>
        startYear is >= MinStartYear and <= MaxStartYear
            ? new TaxYear(startYear)
            : throw new ArgumentOutOfRangeException(nameof(startYear), startYear, $"Tax year must start between {MinStartYear} and {MaxStartYear}.");

    public static TaxYear Containing(DateOnly date) => FromStartYear(date.Month >= 4 ? date.Year : date.Year - 1);

    public static TaxYear Parse(string value) =>
        TryParse(value, out var taxYear)
            ? taxYear
            : throw new FormatException($"Invalid tax year '{value}'. Expected format 'YYYY-YY', e.g. '2026-27'.");

    public static bool TryParse([NotNullWhen(true)] string? value, out TaxYear taxYear)
    {
        taxYear = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Trim().Split('-');
        if (parts.Length != 2
            || parts[0].Length != 4
            || parts[1].Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var endSuffix)
            || (start + 1) % 100 != endSuffix
            || start is < MinStartYear or > MaxStartYear)
        {
            return false;
        }

        taxYear = new TaxYear(start);
        return true;
    }

    public TaxYear AddYears(int years) => FromStartYear(StartYear + years);

    public bool Contains(DateOnly date) => date >= StartDate && date <= EndDate;

    public int CompareTo(TaxYear other) => StartYear.CompareTo(other.StartYear);

    public static bool operator <(TaxYear left, TaxYear right) => left.CompareTo(right) < 0;

    public static bool operator >(TaxYear left, TaxYear right) => left.CompareTo(right) > 0;

    public static bool operator <=(TaxYear left, TaxYear right) => left.CompareTo(right) <= 0;

    public static bool operator >=(TaxYear left, TaxYear right) => left.CompareTo(right) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{StartYear}-{(StartYear + 1) % 100:D2}");
}
