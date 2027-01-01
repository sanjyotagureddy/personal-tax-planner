using TaxPlanner.Domain;
using TaxPlanner.Domain.Planning;
using TaxPlanner.Domain.Income;
using TaxPlanner.Domain.Tax;

namespace TaxPlanner.Application;

public sealed record TaxYearSettings(
    string TaxYear,
    RegimePreference RegimePreference,
    bool IsGovernmentEmployer,
    decimal OtherTaxableIncome,
    decimal EmployerExcessAccretion,
    bool AutoIncludeEmployeePfInSec123,
    decimal OtherPayrollDeductionsAnnual,
    string ActiveRuleVersionId,
    decimal BonusAmount = 0m)
{
    /// <summary>Settings used until the user saves their own for <paramref name="taxYear"/>.</summary>
    public static TaxYearSettings CreateDefault(string taxYear, string ruleVersionId) =>
        new(taxYear, RegimePreference.Auto, IsGovernmentEmployer: false, OtherTaxableIncome: 0m,
            EmployerExcessAccretion: 0m, AutoIncludeEmployeePfInSec123: false, OtherPayrollDeductionsAnnual: 0m, ruleVersionId, BonusAmount: 0m);
}

public sealed record PersistedConsultingReceipt(
    long Id,
    string TaxYear,
    string ClientName,
    DateOnly InvoiceDate,
    DateOnly? ReceivedDate,
    decimal AmountBeforeGst,
    decimal GstAmount,
    decimal TdsDeducted,
    ReceiptMode ReceiptMode,
    GstSupplyType SupplyType = GstSupplyType.Domestic,
    string Note = "")
{
    public ConsultingReceipt ToEngineModel() =>
        new(ClientName, InvoiceDate, ReceivedDate, AmountBeforeGst, GstAmount, TdsDeducted, ReceiptMode, SupplyType, Note);
}

public sealed record PersistedConsultingExpense(
    long Id,
    string TaxYear,
    string Category,
    DateOnly ExpenseDate,
    decimal Amount,
    bool IsDepreciation = false,
    string Note = "")
{
    public ConsultingExpense ToEngineModel() =>
        new(Category, ExpenseDate, Amount, IsDepreciation, Note);
}

public sealed record PersistedCapitalGainLot(
    long Id,
    string TaxYear,
    AssetCategory AssetCategory,
    string SecurityName,
    DateOnly BuyDate,
    DateOnly? SellDate,
    decimal BuyCost,
    decimal SaleValue,
    decimal? FairMarketValue2018 = null,
    decimal TransferExpenses = 0m,
    decimal Units = 0m,
    string Note = "")
{
    public CapitalGainLot ToEngineModel() =>
        new(AssetCategory, SecurityName, BuyDate, SellDate, BuyCost, SaleValue, FairMarketValue2018, TransferExpenses, Units, Note);
}

public sealed record PersistedOtherIncome(
    long Id,
    string TaxYear,
    OtherIncomeType Type,
    DateOnly Date,
    decimal Amount,
    decimal TdsDeducted = 0m,
    string Description = "",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    TaxPlanner.Domain.Income.HousePropertyDetails? HouseProperty = null)
{
    public OtherIncomeEntry ToEngineModel() =>
        new(Type, Date, Amount, TdsDeducted, Description, HouseProperty);
}

public sealed record PersistedSalaryPeriod(
    long Id,
    string TaxYear,
    string EmployerName,
    DateOnly StartDate,
    DateOnly? EndDate,
    bool IsPreviousEmployer,
    PfCalculationMode PfMode,
    decimal PfRate,
    decimal GratuityRate,
    decimal MinWageRatio,
    decimal ProfessionalTaxAnnual,
    decimal Basic,
    decimal Basket,
    decimal Hra,
    decimal EmployerPf,
    decimal Gratuity,
    decimal EmployerNps,
    decimal EmployeePf,
    decimal OtherCash,
    decimal Superannuation)
{
    public SalaryPeriod ToEngineModel() => SalaryPeriod.FromSimple(
        EmployerName, StartDate, EndDate, Basic, Basket, Hra, EmployerPf, Gratuity,
        EmployerNps, EmployeePf, ProfessionalTaxAnnual, OtherCash, Superannuation,
        PfMode, PfRate, GratuityRate, MinWageRatio, IsPreviousEmployer);
}

public sealed record PersistedSalaryComponent(
    long Id,
    long SalaryPeriodId,
    SalaryComponentCode Code,
    string Label,
    decimal AnnualAmount,
    int SortOrder);

public sealed record PersistedRentPeriod(
    long Id,
    string TaxYear,
    DateOnly StartDate,
    DateOnly EndDate,
    string City,
    decimal MonthlyRent,
    LandlordRelationship LandlordRelationship,
    bool LandlordPanAvailable,
    ProofStatus DocumentationStatus)
{
    public RentPeriod ToEngineModel() =>
        new(StartDate, EndDate, City, MonthlyRent, LandlordRelationship, LandlordPanAvailable, DocumentationStatus);
}

public sealed record PersistedDeduction(
    long Id,
    string TaxYear,
    DeductionCategory Category,
    decimal AmountPaid,
    decimal EligibleAmount,
    bool IsSenior,
    PlanningStatus PlanningStatus,
    ProofStatus ProofStatus,
    string Note)
{
    public DeductionItem ToEngineModel() =>
        new(Category, AmountPaid, EligibleAmount, IsSenior, Note);
}

public sealed record PersistedTaxPayment(
    long Id,
    string TaxYear,
    long? EmployerPeriodId,
    TaxPaymentType Type,
    DateOnly Date,
    decimal Amount,
    string Notes);

public sealed record PersistedSnapshot(
    long Id,
    string TaxYear,
    TaxRegime Regime,
    string RuleVersionId,
    decimal TaxableIncomeRaw,
    decimal TaxableIncomeRounded,
    decimal TotalTaxRaw,
    decimal TotalTaxRounded,
    decimal EffectiveRate,
    string CreatedAtUtc);

public sealed record WorkspaceSnapshot(
    TaxYearSettings Settings,
    List<PersistedSalaryPeriod> SalaryPeriods,
    List<PersistedRentPeriod> RentPeriods,
    List<PersistedDeduction> Deductions,
    List<PersistedTaxPayment> TaxPayments,
    List<PersistedSnapshot> RecentSnapshots,
    List<PersistedConsultingReceipt>? ConsultingReceipts = null,
    List<PersistedConsultingExpense>? ConsultingExpenses = null,
    ConsultingSettings? ConsultingSettings = null,
    List<PersistedCapitalGainLot>? CapitalGainLots = null,
    List<PersistedOtherIncome>? OtherIncomeEntries = null,
    TaxpayerProfile? Profile = null);

public sealed record AttachmentBackupEntry(
    AttachmentCategory OwnerType,
    long OwnerId,
    string OriginalFileName,
    string ContentType,
    string Base64Content);

/// <summary>User-entered data of one tax year included in a backup.</summary>
public sealed record BackupContent(
    TaxYearSettings Settings,
    List<PersistedSalaryPeriod> SalaryPeriods,
    List<PersistedRentPeriod> RentPeriods,
    List<PersistedDeduction> Deductions,
    List<PersistedTaxPayment> TaxPayments,
    List<PersistedConsultingReceipt>? ConsultingReceipts = null,
    List<PersistedConsultingExpense>? ConsultingExpenses = null,
    ConsultingSettings? ConsultingSettings = null,
    List<PersistedCapitalGainLot>? CapitalGainLots = null,
    List<PersistedOtherIncome>? OtherIncomeEntries = null,
    List<AttachmentBackupEntry>? Attachments = null,
    TaxpayerProfile? Profile = null);

public sealed record BackupEnvelope(
    int SchemaVersion,
    string ExportedAtUtc,
    string App,
    string IntegritySha256,
    TaxYearSettings Settings,
    List<PersistedSalaryPeriod> SalaryPeriods,
    List<PersistedRentPeriod> RentPeriods,
    List<PersistedDeduction> Deductions,
    List<PersistedTaxPayment> TaxPayments,
    List<PersistedConsultingReceipt>? ConsultingReceipts = null,
    List<PersistedConsultingExpense>? ConsultingExpenses = null,
    ConsultingSettings? ConsultingSettings = null,
    List<PersistedCapitalGainLot>? CapitalGainLots = null,
    List<PersistedOtherIncome>? OtherIncomeEntries = null,
    List<AttachmentBackupEntry>? Attachments = null,
    TaxpayerProfile? Profile = null);

public sealed record LocalSeedFile(
    int SchemaVersion,
    bool LocalOnly,
    SeedTaxProfile? TaxProfile,
    SeedSalaryProfile? SalaryProfile,
    SeedRentProfile? RentProfile,
    List<SeedDeduction>? Deductions);

public sealed record SeedTaxProfile(
    string? TaxYear,
    string? RegimePreference,
    string? IncomeMode);

public sealed record SeedSalaryProfile(
    string? EffectiveDate,
    string? EmployerName,
    decimal Basic,
    decimal BasketAllowances,
    decimal Hra,
    decimal EmployerPF,
    decimal Gratuity,
    decimal EmployerNPS,
    decimal EmployeePF,
    decimal ProfessionalTaxAnnual,
    SeedDerivationRules? DerivationRules);

public sealed record SeedDerivationRules(
    string? EmployerPfMode,
    decimal EmployerPfRate,
    decimal GratuityRateOfWages,
    decimal MinWageShareOfRemuneration);

public sealed record SeedRentProfile(
    string? TaxYear,
    string? City,
    decimal MonthlyRent,
    string? StartDate,
    string? EndDate,
    string? LandlordRelationship,
    string? DocumentationStatus);

public sealed record SeedDeduction(
    string? Category,
    decimal PlannedEligibleAmount,
    string? Note);

public sealed record WhatIfPreviewRequest(
    string TaxYear,
    decimal MonthlyRent,
    string City,
    decimal Sec123,
    decimal Sec124OwnNps,
    decimal Sec126Self,
    decimal Sec126Parents,
    bool ParentsSenior,
    decimal Sec133,
    decimal HomeLoanInterest,
    decimal OtherTaxableIncome,
    decimal TdsPaid,
    long? ScenarioId = null,
    decimal? BonusAmount = null,
    bool IncludeSalary = true,
    bool IncludeConsulting = true,
    bool IncludeCapitalGains = true,
    bool IncludeOtherIncome = true,
    DateOnly? SwitchRentFromDate = null,
    decimal? SwitchMonthlyRent = null,
    string? SwitchCity = null)
{
    /// <summary>Deductions entered on the Tax Calculator, in a stable order; zero amounts are omitted.</summary>
    public IEnumerable<DeductionItem> ToDeductionItems()
    {
        if (Sec123 > 0m) yield return new DeductionItem(DeductionCategory.Sec123, Sec123, Sec123);
        if (Sec124OwnNps > 0m) yield return new DeductionItem(DeductionCategory.Sec124OwnNps, Sec124OwnNps, Sec124OwnNps);
        if (Sec126Self > 0m) yield return new DeductionItem(DeductionCategory.Sec126SelfFamily, Sec126Self, Sec126Self);
        if (Sec126Parents > 0m) yield return new DeductionItem(DeductionCategory.Sec126Parents, Sec126Parents, Sec126Parents, ParentsSenior);
        if (Sec133 > 0m) yield return new DeductionItem(DeductionCategory.Sec133, Sec133, Sec133);
        if (HomeLoanInterest > 0m) yield return new DeductionItem(DeductionCategory.HomeLoanInterest, HomeLoanInterest, HomeLoanInterest);
    }
}

public sealed record PersistedScenario(
    long Id,
    string TaxYear,
    string Name,
    HikeBasis Basis,
    decimal? HikePercent,
    decimal? TargetAmount,
    ComponentMode ComponentMode,
    bool LockGratuity,
    SalaryComponentCode BalancingComponent,
    DateOnly? EffectiveDate,
    string BonusLabel,
    decimal BonusAmount,
    decimal EmployerNpsRatePercent,
    string CreatedAtUtc,
    decimal? LockedBasic = null,
    decimal? LockedHra = null,
    decimal? LockedEmployerPf = null);

public sealed record PersistedAttachment(
    long Id,
    string TaxYear,
    AttachmentCategory OwnerType,
    long OwnerId,
    string OriginalFileName,
    string StoredFileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    string UploadedAtUtc);

public sealed record RecommendationState(
    string TaxYear,
    string RuleKey,
    RecommendationStatus Status,
    string UpdatedAtUtc);

public sealed record AdvanceTaxMilestone(
    string Label,
    DateOnly DueDate,
    decimal CumulativePercent,
    decimal CumulativeTarget,
    decimal PaidByDueDate,
    decimal Shortfall);

public sealed record MonthlyCashflowRow(
    int Year,
    int Month,
    decimal GrossPay,
    decimal EmployeePf,
    decimal ProfessionalTax,
    decimal EstimatedTds,
    decimal EstimatedNetPay,
    decimal RentPaid,
    decimal HraExemption,
    decimal RecordedPayments,
    bool IsPastMonth);

public sealed record DeductionHeadroomRow(
    string Label,
    DeductionCategory Category,
    decimal UsedAmount,
    decimal? CapAmount,
    decimal RemainingAmount,
    string RegimeNote);

public sealed record PlannerSummary(
    TaxComparisonResult Comparison,
    List<PersistedDeduction> Deductions,
    List<DeductionHeadroomRow> Headrooms,
    List<PersistedAttachment> Attachments,
    List<(TaxSuggestion Suggestion, RecommendationStatus Status)> Suggestions,
    List<PersistedTaxPayment> TaxPayments,
    List<PersistedSalaryPeriod> SalaryPeriods,
    List<MonthlyCashflowRow> MonthlyCashflow,
    List<AdvanceTaxMilestone> AdvanceTaxMilestones,
    TaxRuleProfile Rule,
    AdvanceTaxSummary? AdvanceTaxSummary = null,
    List<OptimisationIdea>? OptimisationIdeas = null);

public sealed record DashboardSummary(
    WorkspaceSnapshot Workspace,
    TaxComparisonResult Comparison,
    decimal DeclaredDeductionsTotal,
    string PrimaryCity,
    decimal? BreakEvenRentMonthly);

public sealed record HraAnalysisResult(
    List<PersistedRentPeriod> RentPeriods,
    List<HraMonthBreakdown> Months,
    List<RentScenarioPoint> Scenarios,
    decimal TotalHraExemption,
    decimal MaxAnnualExemption,
    decimal ThresholdMonthlyRent,
    decimal? BreakEvenMonthlyRent,
    string AnalysisCity,
    TaxRuleProfile Rule);

/// <summary>Port for loading and creating versioned tax rules (implemented in TaxPlanner.Infrastructure.Rules).</summary>
public interface IRuleCatalog
{
    IReadOnlyList<TaxRuleProfile> LoadAll();
    TaxRuleProfile GetActiveRule(string taxYear, string? preferredVersionId = null);
    Task<TaxRuleProfile> SaveNewRuleAsync(TaxRuleProfile profile, CancellationToken cancellationToken = default);
}

/// <summary>Records immutable rule profile versions in the database audit table.</summary>
public interface IRuleVersionRegistry
{
    Task RegisterAsync(IEnumerable<TaxRuleProfile> profiles, CancellationToken cancellationToken = default);
}

public sealed record BrokerImportResult(
    string DetectedFormat,
    string? StatementTaxYear,
    List<CapitalGainLot> Imported,
    int DuplicateCount,
    decimal ReportedNonSttCharges,
    decimal ReportedStt,
    List<string> Warnings,
    List<string> Errors);

/// <summary>Parses broker/distributor capital-gains XLSX statements (Upstox Equities, FundsIndia MF) with PII stripped and duplicate detection.</summary>
public interface IBrokerStatementImporter
{
    BrokerImportResult ImportXlsx(Stream xlsxStream, IEnumerable<CapitalGainLot> existing);
}
