using TaxPlanner.Domain;

namespace TaxPlanner.Web.Services;

/// <summary>Human-readable labels for planning enums shown in tables, badges and status messages.</summary>
public static class EnumLabels
{
    public static string Label(this TaxPaymentType type) => type switch
    {
        TaxPaymentType.Tds => "TDS",
        TaxPaymentType.ProjectedTds => "Projected TDS",
        TaxPaymentType.AdvanceTax => "Advance Tax",
        TaxPaymentType.SelfAssessment => "Self-Assessment Tax",
        _ => type.ToString(),
    };

    public static string Label(this AttachmentCategory category) => category switch
    {
        AttachmentCategory.HraForm124 => "HRA / Form 124",
        AttachmentCategory.Sec123 => "Sec. 123 (80C)",
        AttachmentCategory.Sec124 => "Sec. 124 (NPS)",
        AttachmentCategory.Sec126 => "Sec. 126 (80D)",
        AttachmentCategory.TdsForm16 => "TDS / Form 16",
        AttachmentCategory.General => "General",
        _ => category.ToString(),
    };

    public static string Label(this RecommendationStatus status) => status switch
    {
        RecommendationStatus.NotApplicable => "Not applicable",
        _ => status.ToString(),
    };

    public static string Label(this ProofStatus status) => status switch
    {
        ProofStatus.NotStarted => "Not Started",
        ProofStatus.ProofUploaded => "Proof Uploaded",
        _ => status.ToString(),
    };
}