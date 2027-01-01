namespace TaxPlanner.Domain.Income;

/// <summary>Annual let-out property inputs, before applying the taxpayer's ownership share.</summary>
public sealed record HousePropertyDetails(
    decimal MunicipalTaxesPaid,
    decimal LoanInterest,
    decimal OwnershipPercent = 100m);

public sealed record HousePropertySummary(
    decimal GrossRent,
    decimal MunicipalTaxes,
    decimal NetAnnualValue,
    decimal StandardDeduction,
    decimal LoanInterest,
    decimal Income,
    decimal CashIncome);

public static class HousePropertyCalculator
{
    public static HousePropertySummary Calculate(decimal grossAnnualValue, HousePropertyDetails details)
    {
        if (grossAnnualValue < 0m || details.MunicipalTaxesPaid < 0m || details.LoanInterest < 0m
            || details.OwnershipPercent <= 0m || details.OwnershipPercent > 100m)
            throw new ArgumentException("Property amounts must be non-negative and ownership must be greater than 0 and at most 100 percent.");
        var share = details.OwnershipPercent / 100m;
        var gross = grossAnnualValue * share;
        var municipal = details.MunicipalTaxesPaid * share;
        var nav = Math.Max(0m, gross - municipal);
        var standard = nav * 0.30m;
        var interest = details.LoanInterest * share;
        return new(gross, municipal, nav, standard, interest, nav - standard - interest,
            gross - municipal - interest);
    }
}
