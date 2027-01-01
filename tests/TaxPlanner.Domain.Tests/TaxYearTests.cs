using TaxPlanner.Domain.Common;

namespace TaxPlanner.Domain.Tests;

public sealed class TaxYearTests
{
    [Fact]
    public void Parse_ValidValue_ExposesAprilToMarchRange()
    {
        var ty = TaxYear.Parse("2026-27");

        Assert.Equal(2026, ty.StartYear);
        Assert.Equal(new DateOnly(2026, 4, 1), ty.StartDate);
        Assert.Equal(new DateOnly(2027, 3, 31), ty.EndDate);
        Assert.Equal("2026-27", ty.ToString());
    }

    [Fact]
    public void Months_RunFromAprilToMarchAcrossCalendarYears()
    {
        var months = TaxYear.Parse("2026-27").Months;

        Assert.Equal(12, months.Length);
        Assert.Equal((2026, 4), months[0]);
        Assert.Equal((2026, 12), months[8]);
        Assert.Equal((2027, 1), months[9]);
        Assert.Equal((2027, 3), months[11]);
    }

    [Fact]
    public void CenturyRollover_FormatsTwoDigitSuffix()
    {
        Assert.Equal("2099-00", TaxYear.FromStartYear(2099).ToString());
        Assert.True(TaxYear.TryParse("2099-00", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026")]
    [InlineData("2026-28")]
    [InlineData("2026/27")]
    [InlineData("26-27")]
    [InlineData("1999-00")]
    [InlineData("+2026-27")]
    public void TryParse_RejectsMalformedValues(string? value)
    {
        Assert.False(TaxYear.TryParse(value, out _));
        if (value is not null)
            Assert.Throws<FormatException>(() => TaxYear.Parse(value));
    }

    [Theory]
    [InlineData(2027, 3, 31, "2026-27")]
    [InlineData(2027, 4, 1, "2027-28")]
    [InlineData(2026, 4, 1, "2026-27")]
    public void Containing_MapsDateToItsTaxYear(int year, int month, int day, string expected)
    {
        var date = new DateOnly(year, month, day);

        var ty = TaxYear.Containing(date);

        Assert.Equal(expected, ty.ToString());
        Assert.True(ty.Contains(date));
        Assert.False(ty.AddYears(1).Contains(date));
    }
}
