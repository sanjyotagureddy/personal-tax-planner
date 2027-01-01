namespace TaxPlanner.Domain;

public enum RegimePreference
{
    Auto,
    New,
    Old
}

public enum TaxPaymentType
{
    Tds,
    ProjectedTds,
    AdvanceTax,
    SelfAssessment
}

public enum PlanningStatus
{
    Planned,
    Paid
}

/// <summary>Proof/documentation lifecycle shared by deductions and rent (Form 124) records.</summary>
public enum ProofStatus
{
    NotStarted,
    Declared,
    ProofUploaded,
    Verified
}

public enum LandlordRelationship
{
    Unspecified,
    Unrelated,
    Parent,
    Relative,
    Spouse
}

public enum AttachmentCategory
{
    General,
    HraForm124,
    Sec123,
    Sec124,
    Sec126,
    TdsForm16
}

public enum RecommendationStatus
{
    Active,
    Reviewed,
    NotApplicable
}

public enum ReceiptMode
{
    BankTransfer,
    Upi,
    WireExport,
    Cheque,
    Cash
}

public enum GstSupplyType
{
    Domestic,
    ExportZeroRated
}

public enum ConsultingMethod
{
    PresumptiveSec58,
    ActualExpenses
}

public enum AssetCategory
{
    ListedEquity,
    EquityMutualFund,
    DebtMutualFund,
    GoldOrOtherFund,
    UnlistedEquity
}

public enum OtherIncomeType
{
    SavingsInterest,
    FdInterest,
    Dividend,
    OtherSlab,
    HouseProperty
}

public enum AgeBracket
{
    Under60,
    Senior60To79,
    SuperSenior80Plus
}
