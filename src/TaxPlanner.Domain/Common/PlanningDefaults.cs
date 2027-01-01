namespace TaxPlanner.Domain.Common;

/// <summary>Defaults applied when the user (or a seed file) has not provided a value.</summary>
public static class PlanningDefaults
{
    /// <summary>Employer EPF contribution as a share of Basic.</summary>
    public const decimal EmployerPfRate = 0.12m;

    /// <summary>Gratuity accrual ≈ 15/26 days of Basic+DA per year of service ≈ 4.81%.</summary>
    public const decimal GratuityRate = 0.0481m;

    /// <summary>Minimum share of remuneration that must be "wages" under the new labour codes.</summary>
    public const decimal MinWageRatio = 0.50m;

    public const decimal ProfessionalTaxAnnual = 2_500m;

    public const string City = "Pune";

    public const string EmployerName = "Current Employer";

    public const string BonusLabel = "One-time Bonus";
}