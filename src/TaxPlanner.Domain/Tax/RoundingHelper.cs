using TaxPlanner.Domain;
using TaxPlanner.Domain.Tax;
using TaxPlanner.Domain.Common;
namespace TaxPlanner.Domain.Tax;

public static class RoundingHelper
{
    /// <summary>
    /// Statutory rounding per Section 516, Income-tax Act, 2025:
    /// drop paise (truncate toward zero), then round to the nearest multiple of 10
    /// (5 or more rounds away from zero).
    /// </summary>
    public static decimal ApplySec516(decimal amount, RoundingPolicy policy)
    {
        if (!policy.Enabled || policy.MultipleOf <= 1)
            return amount;

        var multiple = policy.MultipleOf;
        var truncated = Math.Truncate(amount);
        var sign = truncated < 0 ? -1m : 1m;
        var absRupees = Math.Abs(truncated);
        var remainder = absRupees % multiple;
        var baseVal = absRupees - remainder;
        var rounded = remainder >= (multiple / 2m) ? baseVal + multiple : baseVal;
        return sign * rounded;
    }

    public static decimal RoundRupee(decimal amount) =>
        Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    public static decimal RoundPaise(decimal amount) =>
        Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
