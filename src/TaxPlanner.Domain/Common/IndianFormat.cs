using System.Globalization;

namespace TaxPlanner.Domain.Common;

/// <summary>
/// Single culture used for all user-facing domain text (warnings, trace formulas, suggestions)
/// so rupee amounts use Indian digit grouping (₹6,90,000) regardless of the host machine's culture.
/// </summary>
public static class IndianFormat
{
    public static CultureInfo Culture { get; } = CultureInfo.GetCultureInfo("en-IN");
}