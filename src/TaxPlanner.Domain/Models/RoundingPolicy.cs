namespace TaxPlanner.Domain;

public sealed record RoundingPolicy(
    bool Enabled,
    string Citation,
    int MultipleOf,
    bool RoundTaxableIncome,
    bool RoundFinalTax);
