using System.Globalization;

namespace TaxPlanner.Web.Services;

public static class FormatInr
{
    private static readonly CultureInfo IndiaCulture = CultureInfo.GetCultureInfo("en-IN");

    public static string Currency(decimal amount)
    {
        var sign = amount < 0m ? "−" : "";
        return $"{sign}₹{Math.Abs(amount).ToString("N0", IndiaCulture)}";
    }

    public static string CurrencyExact(decimal amount)
    {
        var sign = amount < 0m ? "−" : "";
        return $"{sign}₹{Math.Abs(amount).ToString("N2", IndiaCulture)}";
    }

    public static string Percent(decimal ratio, int decimals = 1) =>
        (ratio * 100m).ToString($"N{decimals}", CultureInfo.InvariantCulture) + "%";

    public static string MonthLabel(int year, int month) =>
        new DateOnly(year, month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);
}
