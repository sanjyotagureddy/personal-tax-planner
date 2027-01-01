using TaxPlanner.Domain.Common;
using TaxPlanner.Domain.Income;

namespace TaxPlanner.Domain;

public enum TaxRegime
{
    New,
    Old
}

public enum HikeBasis
{
    BaseSalary,
    Ctc
}

public enum ComponentMode
{
    Proportional,
    Custom
}

public enum RuleStatus
{
    Draft,
    Verified
}

public enum WarningSeverity
{
    Info,
    Warning,
    Error
}

public enum DeductionCategory
{
    Sec123,
    Sec124EmployerNps,
    Sec124OwnNps,
    Sec126SelfFamily,
    Sec126Parents,
    Sec133,
    HomeLoanInterest,
    Other
}

public enum SalaryComponentCode
{
    Basic,
    Basket,
    Hra,
    EmployerPf,
    Gratuity,
    EmployerNps,
    EmployeePf,
    Superannuation,
    OtherCash,
    OtherCtc
}

public sealed record HraRuleConfig(
    decimal MetroRate,
    decimal NonMetroRate,
    decimal SalaryPercentThreshold,
    decimal LandlordPanAnnualThreshold,
    string Citation,
    string FormCitation,
    List<string> MetroCities);

public sealed record EmployerContributionCapConfig(
    decimal AnnualLimit,
    string Citation);

public sealed record EpfRuleConfig(
    decimal DefaultRate,
    decimal StatutoryMonthlyWageCeiling,
    string CeilingEffectiveFrom);

public sealed record WageRuleConfig(
    decimal MinWageShareOfRemuneration,
    string Enforcement,
    string Citation);

public sealed record DeductionLimitsConfig(
    decimal Sec123Max,
    decimal Sec124EmployerNpsNewRate,
    decimal Sec124EmployerNpsOldPrivateRate,
    decimal Sec124EmployerNpsOldGovtRate,
    decimal Sec124OwnNpsOldMax,
    decimal Sec126SelfFamilyNormalMax,
    decimal Sec126SelfFamilySeniorMax,
    decimal Sec126ParentsNormalMax,
    decimal Sec126ParentsSeniorMax,
    decimal HomeLoanSelfOccupiedOldMax);

public sealed record TaxSlab(
    decimal From,
    decimal? To,
    decimal Rate);

public sealed record RebateConfig(
    decimal MaxTaxableIncome,
    decimal MaxRebate,
    bool HasMarginalRelief);

public sealed record SurchargeTier(
    decimal Threshold,
    decimal Rate,
    decimal PreviousRate);

public sealed record RegimeRuleConfig(
    decimal StandardDeduction,
    bool AllowsHra,
    bool AllowsProfessionalTax,
    bool AllowsSec123,
    bool AllowsSec124EmployerNps,
    bool AllowsSec124OwnNps,
    bool AllowsSec126,
    bool AllowsSec133,
    bool AllowsHomeLoanSelfOccupied,
    List<TaxSlab> Slabs,
    RebateConfig Rebate,
    List<SurchargeTier> SurchargeTiers);

public sealed record PresumptiveRuleConfig(
    string Citation,
    decimal DeemedProfitRate,
    decimal BaseGrossReceiptLimit,
    decimal EnhancedGrossReceiptLimit,
    decimal MaxCashReceiptShareForEnhanced,
    decimal WarningThresholdShare,
    bool GstExcludedFromGrossReceipts,
    string GstNote,
    decimal GstRegistrationThresholdServices,
    decimal GstSpecialStateThresholdServices,
    int Gstr1MonthlyDueDay,
    int Gstr1QuarterlyDueDay,
    int Gstr3bMonthlyDueDay,
    int Gstr3bQuarterlyDueDay,
    string RegimeSwitchCitation,
    List<string> Sources);

public sealed record CapitalGainsRuleConfig(
    decimal StcgEquityRate,
    string StcgEquityCitation,
    decimal LtcgEquityRate,
    decimal LtcgEquityAnnualExemption,
    string LtcgEquityCitation,
    int EquityLongTermHoldingMonths,
    string DebtFundSlabRateCutoffDate,
    string GrandfatheredFmvDate,
    decimal SpecialRateSurchargeCap,
    string SurchargeCapCitation,
    string RebateCitation,
    int LossCarryForwardYears,
    List<string> Sources);

public sealed record AdvanceTaxInstallmentRule(
    string Label,
    int Month,
    int Day,
    decimal CumulativePercent);

public sealed record AdvanceTaxRuleConfig(
    decimal LiabilityThreshold,
    decimal DefaultInterestRatePerMonth,
    decimal MinAdvanceTaxShareForNoSec424,
    string LateFilingCitation,
    string DefaultInterestCitation,
    string DefermentInterestCitation,
    int PresumptiveSingleDueMonth,
    int PresumptiveSingleDueDay,
    List<AdvanceTaxInstallmentRule> Installments,
    List<string> Sources);

public sealed record TaxRuleProfile(
    string VersionId,
    string TaxYear,
    string EffectiveFrom,
    string EffectiveTo,
    RuleStatus Status,
    string? VerifiedOn,
    List<string> SourceLinks,
    string Notes,
    RoundingPolicy RoundingPolicy,
    decimal CessRate,
    HraRuleConfig Hra,
    EmployerContributionCapConfig EmployerContributionCap,
    EpfRuleConfig Epf,
    WageRuleConfig WageRule,
    DeductionLimitsConfig DeductionLimits,
    RegimeRuleConfig NewRegime,
    RegimeRuleConfig OldRegime,
    PresumptiveRuleConfig? Presumptive = null,
    CapitalGainsRuleConfig? CapitalGains = null,
    AdvanceTaxRuleConfig? AdvanceTax = null);

public sealed record SalaryComponent(
    SalaryComponentCode Code,
    string Label,
    decimal AnnualAmount,
    bool PaidMonthly = true,
    bool Taxable = true,
    bool PfBasis = false,
    bool HraBasis = false,
    bool IsFixed = false);

public sealed record SalaryPeriod(
    string EmployerName,
    DateOnly StartDate,
    DateOnly? EndDate,
    bool IsPreviousEmployer,
    PfCalculationMode PfMode,
    decimal PfRate,
    decimal GratuityRate,
    decimal MinWageRatio,
    decimal ProfessionalTaxAnnual,
    List<SalaryComponent> Components)
{
    public static SalaryPeriod FromSimple(
        string employerName,
        DateOnly startDate,
        DateOnly? endDate,
        decimal basic,
        decimal basket,
        decimal hra,
        decimal employerPf,
        decimal gratuity,
        decimal employerNps = 0m,
        decimal employeePf = 0m,
        decimal professionalTaxAnnual = PlanningDefaults.ProfessionalTaxAnnual,
        decimal otherCash = 0m,
        decimal superannuation = 0m,
        PfCalculationMode pfMode = PfCalculationMode.PercentOfBasic,
        decimal pfRate = PlanningDefaults.EmployerPfRate,
        decimal gratuityRate = PlanningDefaults.GratuityRate,
        decimal minWageRatio = PlanningDefaults.MinWageRatio,
        bool isPreviousEmployer = false)
    {
        var components = new List<SalaryComponent>
        {
            new(SalaryComponentCode.Basic, "Basic Salary", basic, PaidMonthly: true, Taxable: true, PfBasis: true, HraBasis: true),
            new(SalaryComponentCode.Basket, "Basket of Allowances", basket, PaidMonthly: true, Taxable: true, PfBasis: false, HraBasis: false),
            new(SalaryComponentCode.Hra, "House Rent Allowance (HRA)", hra, PaidMonthly: true, Taxable: true, PfBasis: false, HraBasis: false),
            new(SalaryComponentCode.EmployerPf, "Employer PF", employerPf, PaidMonthly: false, Taxable: false, PfBasis: false, HraBasis: false),
            new(SalaryComponentCode.Gratuity, "Gratuity", gratuity, PaidMonthly: false, Taxable: false, PfBasis: false, HraBasis: false),
        };
        if (employerNps > 0)
            components.Add(new(SalaryComponentCode.EmployerNps, "Employer NPS (Sec. 124(1))", employerNps, PaidMonthly: false, Taxable: false));
        if (employeePf > 0)
            components.Add(new(SalaryComponentCode.EmployeePf, "Employee PF", employeePf, PaidMonthly: true, Taxable: false));
        if (superannuation > 0)
            components.Add(new(SalaryComponentCode.Superannuation, "Employer Superannuation", superannuation, PaidMonthly: false, Taxable: false));
        if (otherCash > 0)
            components.Add(new(SalaryComponentCode.OtherCash, "Other Taxable Cash Allowances", otherCash, PaidMonthly: true, Taxable: true));

        return new SalaryPeriod(employerName, startDate, endDate, isPreviousEmployer, pfMode, pfRate, gratuityRate, minWageRatio, professionalTaxAnnual, components);
    }
}

public sealed record RentPeriod(
    DateOnly StartDate,
    DateOnly EndDate,
    string City,
    decimal MonthlyRent,
    LandlordRelationship LandlordRelationship = LandlordRelationship.Unspecified,
    bool LandlordPanAvailable = false,
    ProofStatus DocumentationStatus = ProofStatus.NotStarted);

public sealed record DeductionItem(
    DeductionCategory Category,
    decimal AmountPaid,
    decimal EligibleAmount,
    bool IsSenior = false,
    string Note = "");

public sealed record BonusItem(
    string Label,
    decimal Amount,
    DateOnly PaymentDate);

public sealed record ValidationWarning(
    string Code,
    WarningSeverity Severity,
    string Message);

public sealed record TraceNode(
    string Step,
    string Formula,
    string Inputs,
    string? Limit,
    string? Citation,
    decimal RawAmount,
    decimal? RoundedAmount = null,
    string? Note = null);

public sealed record SlabLine(
    decimal From,
    decimal? To,
    decimal Rate,
    decimal TaxableSlice,
    decimal Tax);

public sealed record DeductionLine(
    DeductionCategory Category,
    string Label,
    decimal Claimed,
    decimal Allowed,
    decimal? Cap,
    string? Note = null);

public sealed record HraMonthBreakdown(
    int MonthIndex,
    int Year,
    int Month,
    string City,
    bool IsMetro,
    decimal EligibleSalary,
    decimal HraReceived,
    decimal RentPaid,
    decimal LimbActualHra,
    decimal LimbCityPercent,
    decimal LimbRentMinus10,
    decimal Exemption,
    string LimitingLimb);

public sealed record SalarySummary(
    decimal Basic,
    decimal Basket,
    decimal Wages,
    decimal Hra,
    decimal OtherCash,
    decimal BaseSalaryGross,
    decimal EmployerPf,
    decimal Remuneration,
    decimal Gratuity,
    decimal EmployerNps,
    decimal Superannuation,
    decimal OtherCtc,
    decimal EmployeePf,
    decimal AnnualCtc,
    decimal WagesToRemunerationRatio,
    decimal CombinedEmployerRetirementContributions,
    decimal EmployerContributionExcess,
    decimal ProfessionalTaxAnnual,
    decimal MonthlyGross,
    List<ValidationWarning> Warnings);

public sealed record ConsultingReceipt(
    string ClientName,
    DateOnly InvoiceDate,
    DateOnly? ReceivedDate,
    decimal AmountBeforeGst,
    decimal GstAmount,
    decimal TdsDeducted,
    ReceiptMode ReceiptMode,
    GstSupplyType SupplyType = GstSupplyType.Domestic,
    string Note = "");

public sealed record ConsultingExpense(
    string Category,
    DateOnly ExpenseDate,
    decimal Amount,
    bool IsDepreciation = false,
    string Note = "");

public sealed record TaxpayerProfile(
    string DisplayName = "Primary Profile",
    bool IsResident = true,
    AgeBracket AgeBracket = AgeBracket.Under60,
    bool IsGovernmentEmployer = false,
    string DefaultCity = "Pune",
    bool IsGstRegistered = false,
    bool IsQrmpFiler = false,
    bool IsSpecialCategoryState = false,
    bool HasOptedOutToOldRegime = false,
    bool HasUsedOneTimeSwitchBack = false);

public sealed record ConsultingSettings(
    ConsultingMethod Method = ConsultingMethod.PresumptiveSec58,
    decimal? DeclaredProfitOverride = null,
    bool IsGstRegistered = false,
    bool IsQrmpFiler = false,
    bool IsSpecialCategoryState = false,
    bool HasOptedOutToOldRegime = false,
    bool HasUsedOneTimeSwitchBack = false);

public sealed record CapitalGainLot(
    AssetCategory AssetCategory,
    string SecurityName,
    DateOnly BuyDate,
    DateOnly? SellDate,
    decimal BuyCost,
    decimal SaleValue,
    decimal? FairMarketValue2018 = null,
    decimal TransferExpenses = 0m,
    decimal Units = 0m,
    string Note = "");

public sealed record OtherIncomeEntry(
    OtherIncomeType Type,
    DateOnly Date,
    decimal Amount,
    decimal TdsDeducted = 0m,
    string Description = "",
    HousePropertyDetails? HouseProperty = null);

public sealed record IncomeSourcesSummary(
    bool HasSalary,
    bool HasConsulting,
    bool HasCapitalGains,
    bool HasOtherIncome)
{
    public bool HasAnyIncome => HasSalary || HasConsulting || HasCapitalGains || HasOtherIncome;

    public string BadgeLabel
    {
        get
        {
            var labels = new List<string>(4);
            if (HasSalary) labels.Add("Salary");
            if (HasConsulting) labels.Add("Consulting");
            if (HasCapitalGains) labels.Add("Capital Gains");
            if (HasOtherIncome) labels.Add("Other Income");
            return labels.Count == 0 ? "No Income" : string.Join(" + ", labels);
        }
    }
}

public sealed record GstReturnDueDate(string ReturnName, string PeriodLabel, DateOnly DueDate);

public sealed record ConsultingCalculationResult(
    decimal GrossReceipts,
    decimal TotalGstCollected,
    decimal TotalTdsDeducted,
    decimal CashReceipts,
    decimal NonCashReceipts,
    decimal CashReceiptShare,
    decimal ApplicablePresumptiveLimit,
    bool IsEnhancedLimitApplicable,
    bool IsPresumptiveEligible,
    decimal PresumptiveDeemedProfit,
    decimal PresumptiveDeclaredProfit,
    decimal TotalExpenses,
    decimal TotalDepreciation,
    decimal ActualProfitRaw,
    decimal ActualProfitTaxable,
    ConsultingMethod SelectedMethod,
    decimal TaxableProfitUsed,
    bool BooksAndAuditRequired,
    decimal GstTurnover,
    decimal GstThreshold,
    bool GstRegistrationRequired,
    bool HasExportOfServices,
    List<GstReturnDueDate> UpcomingGstDueDates,
    List<ValidationWarning> Warnings);

public sealed record TaxCalculationInput(
    string TaxYear,
    bool IsGovernmentEmployer,
    List<SalaryPeriod> SalaryPeriods,
    List<RentPeriod> RentPeriods,
    List<DeductionItem> Deductions,
    decimal OtherTaxableIncome,
    decimal TdsPaid,
    decimal EmployerExcessAccretion,
    TaxRuleProfile RuleProfile,
    List<BonusItem>? BonusItems = null,
    bool AutoIncludeEmployeePfInSec123 = true,
    decimal OtherPayrollDeductionsAnnual = 0m,
    List<ConsultingReceipt>? ConsultingReceipts = null,
    List<ConsultingExpense>? ConsultingExpenses = null,
    ConsultingSettings? ConsultingSettings = null,
    List<CapitalGainLot>? CapitalGainLots = null,
    List<OtherIncomeEntry>? OtherIncomeEntries = null,
    decimal BroughtForwardShortTermLoss = 0m,
    decimal BroughtForwardLongTermLoss = 0m,
    bool IsResident = true,
    AgeBracket AgeBracket = AgeBracket.Under60);

public sealed record RegimeTaxResult(
    TaxRegime Regime,
    decimal GrossSalary,
    decimal BonusIncome,
    decimal EmployerPerquisiteExcess,
    decimal EmployerPerquisiteAccretion,
    decimal HraExemption,
    decimal StandardDeduction,
    decimal ProfessionalTaxDeduction,
    decimal TaxableBeforeDeductions,
    List<DeductionLine> DeductionLines,
    decimal TotalDeductions,
    decimal OtherTaxableIncome,
    decimal TaxableIncomeRaw,
    decimal TaxableIncomeRounded,
    List<SlabLine> SlabLines,
    decimal SlabTax,
    decimal Rebate,
    decimal RebateMarginalRelief,
    decimal TaxAfterRebate,
    decimal SurchargeRate,
    decimal Surcharge,
    decimal SurchargeMarginalRelief,
    decimal TaxBeforeCess,
    decimal Cess,
    decimal TotalTaxRaw,
    decimal TotalTaxRounded,
    decimal EffectiveTaxRate,
    decimal AnnualTakeHome,
    decimal MonthlyTakeHome,
    decimal TdsPaid,
    decimal TdsGap,
    List<TraceNode> Trace,
    List<ValidationWarning> Warnings,
    decimal ConsultingTaxableIncome = 0m,
    decimal DividendIncome = 0m,
    decimal SpecialRateStcgEquity = 0m,
    decimal SpecialRateLtcgEquity = 0m,
    decimal SpecialRateTax = 0m,
    decimal BasicExemptionUsedOnSpecialGains = 0m,
    decimal SpecialRateOtherLtcg = 0m,
    decimal SlabRateCapitalGains = 0m);

public sealed record TaxComparisonResult(
    string TaxYear,
    string RuleVersion,
    RuleStatus RuleStatus,
    IncomeSourcesSummary ActiveSources,
    SalarySummary SalarySummary,
    List<HraMonthBreakdown> HraMonthlyBreakdowns,
    RegimeTaxResult NewRegime,
    RegimeTaxResult OldRegime,
    TaxRegime RecommendedRegime,
    decimal AnnualSavings,
    List<ValidationWarning> SharedWarnings,
    ConsultingCalculationResult? ConsultingSummary = null,
    CapitalGainsSummary? CapitalGainsSummary = null);

public sealed record HikeScenarioRequest(
    string Name,
    HikeBasis Basis,
    decimal? HikePercent,
    decimal? TargetAmount,
    ComponentMode ComponentMode,
    Dictionary<SalaryComponentCode, decimal>? FixedOrOverrideAmounts = null,
    SalaryComponentCode? BalancingComponent = null,
    DateOnly? EffectiveDate = null,
    List<BonusItem>? Bonuses = null);

public sealed record HikeScenarioResult(
    string Name,
    SalarySummary BaselineSummary,
    TaxComparisonResult BaselineTax,
    SalaryPeriod RevisedPeriod,
    SalarySummary RevisedSummary,
    decimal BaseChangeAmount,
    decimal BaseChangePercent,
    decimal CtcChangeAmount,
    decimal CtcChangePercent,
    TaxComparisonResult TaxResult,
    decimal AnnualPostTaxIncrement,
    decimal MonthlyPostTaxIncrement,
    decimal IncrementalTax,
    decimal EffectivePostTaxHikePercent,
    List<ValidationWarning> Warnings,
    int EffectiveMonthCount = 12,
    decimal PostEffectiveMonthlyIncrement = 0m);
