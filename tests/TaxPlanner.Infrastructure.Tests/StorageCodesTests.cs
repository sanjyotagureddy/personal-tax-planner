using TaxPlanner.Domain;
using TaxPlanner.Infrastructure.Persistence;

namespace TaxPlanner.Infrastructure.Tests;

public sealed class StorageCodesTests
{
    [Fact]
    public void ToCode_KeepsLegacyPersistedCodes()
    {
        Assert.Equal("TDS", StorageCodes.ToCode(TaxPaymentType.Tds));
        Assert.Equal("AdvanceTax", StorageCodes.ToCode(TaxPaymentType.AdvanceTax));
        Assert.Equal("HRA-Form124", StorageCodes.ToCode(AttachmentCategory.HraForm124));
        Assert.Equal("TDS-Form16", StorageCodes.ToCode(AttachmentCategory.TdsForm16));
        Assert.Equal("NotApplicable", StorageCodes.ToCode(RecommendationStatus.NotApplicable));
    }

    [Theory]
    [InlineData("TDS", TaxPaymentType.Tds)]
    [InlineData("tds", TaxPaymentType.Tds)]
    [InlineData("SelfAssessment", TaxPaymentType.SelfAssessment)]
    public void Parse_PaymentTypes_IsCaseInsensitive(string code, TaxPaymentType expected) =>
        Assert.Equal(expected, StorageCodes.Parse(code, TaxPaymentType.AdvanceTax));

    [Theory]
    [InlineData("HRA-Form124", AttachmentCategory.HraForm124)]
    [InlineData("hra-form124", AttachmentCategory.HraForm124)]
    [InlineData("TDS-Form16", AttachmentCategory.TdsForm16)]
    [InlineData("Sec126", AttachmentCategory.Sec126)]
    [InlineData("unknown-tag", AttachmentCategory.General)]
    [InlineData(null, AttachmentCategory.General)]
    public void Parse_AttachmentCategories_HandlesLegacyAndUnknownCodes(string? code, AttachmentCategory expected) =>
        Assert.Equal(expected, StorageCodes.Parse(code, AttachmentCategory.General));

    [Theory]
    [InlineData("Parent", LandlordRelationship.Parent)]
    [InlineData("Father", LandlordRelationship.Parent)]
    [InlineData("My wife", LandlordRelationship.Spouse)]
    [InlineData("Brother", LandlordRelationship.Relative)]
    [InlineData("Unrelated", LandlordRelationship.Unrelated)]
    [InlineData("???", LandlordRelationship.Unspecified)]
    public void Parse_LandlordRelationship_MapsLegacyFreeText(string code, LandlordRelationship expected) =>
        Assert.Equal(expected, StorageCodes.Parse(code, LandlordRelationship.Unspecified));

    [Fact]
    public void Parse_UndefinedNumericValue_FallsBack() =>
        Assert.Equal(PlanningStatus.Planned, StorageCodes.Parse("42", PlanningStatus.Planned));
}