using TaxPlanner.Application.Features.Tax;
using TaxPlanner.Domain;

namespace TaxPlanner.Web.ViewModels;

public sealed record TaxComparisonViewModel(
    TaxComparisonResult Comparison,
    BonusTaxBreakdown? BonusBreakdown);
