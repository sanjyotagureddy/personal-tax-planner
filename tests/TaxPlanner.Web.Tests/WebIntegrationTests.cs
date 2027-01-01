using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace TaxPlanner.Web.Tests;

/// <summary>End-to-end WebApplicationFactory smoke tests across every MPA route, CSV export, validation and PRG redirect.</summary>
public sealed partial class WebIntegrationTests : IClassFixture<TaxPlannerWebFactory>
{
    private readonly TaxPlannerWebFactory _factory;

    public WebIntegrationTests(TaxPlannerWebFactory factory) => _factory = factory;

    [Theory]
    [InlineData("/")]
    [InlineData("/Profile")]
    [InlineData("/YearlyIncome")]
    [InlineData("/Salary")]
    [InlineData("/Consulting")]
    [InlineData("/Investments")]
    [InlineData("/Tax")]
    [InlineData("/Scenarios")]
    [InlineData("/YoY")]
    [InlineData("/Hra")]
    [InlineData("/Planner")]
    [InlineData("/Reconcile")]
    [InlineData("/Settings")]
    public async Task AllPages_ReturnOk_WithTaxYearSelector(string route)
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("id=\"active-tax-year\"", html, StringComparison.Ordinal);
        Assert.Contains("TY 2026-27", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/Tax?handler=ExportCsv")]
    [InlineData("/Scenarios?handler=ExportCsv")]
    [InlineData("/Hra?handler=ExportCsv")]
    [InlineData("/YoY?handler=ExportCsv")]
    public async Task CsvExports_ReturnTextCsv(string route)
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SalaryPost_NegativeValue_ReturnsValidationBannerInsteadOfRedirect()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = await GetAntiForgeryTokenAsync(client, "/Salary");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["EmployerName"] = "Test Co",
            ["Components[0].Code"] = "Basic",
            ["Components[0].Label"] = "Basic Salary",
            ["Components[0].AnnualAmount"] = "-100",
            ["ProfessionalTaxAnnual"] = "0",
            ["PfMode"] = "PercentOfBasic",
            ["PfRatePercent"] = "12",
            ["GratuityRatePercent"] = "4.81",
            ["MinWagePercent"] = "50",
        });

        var post = await client.PostAsync("/Salary", form);
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains("Component amount cannot be negative.", await post.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsPost_ValidInput_UsesPostRedirectGet()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = await GetAntiForgeryTokenAsync(client, "/Settings");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["OtherTaxableIncome"] = "0",
            ["EmployerExcessAccretion"] = "0",
            ["OtherPayrollDeductionsAnnual"] = "0",
        });

        var post = await client.PostAsync("/Settings?handler=SaveSettings", form);
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.StartsWith("/Settings", post.Headers.Location?.OriginalString ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TaxPost_WithBonus_DisplaysBonusAcrossTaxDashboardAndCsv()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        var salaryToken = await GetAntiForgeryTokenAsync(client, "/Salary");
        using var salaryForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = salaryToken,
            ["EmployerName"] = "Bonus Web Co",
            ["Components[0].Code"] = "Basic",
            ["Components[0].Label"] = "Basic Salary",
            ["Components[0].AnnualAmount"] = "2000000",
            ["Components[1].Code"] = "Hra",
            ["Components[1].Label"] = "HRA",
            ["Components[1].AnnualAmount"] = "1000000",
            ["ProfessionalTaxAnnual"] = "2500",
            ["PfMode"] = "PercentOfBasic",
            ["PfRatePercent"] = "12",
            ["GratuityRatePercent"] = "4.81",
            ["MinWagePercent"] = "50",
        });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/Salary", salaryForm)).StatusCode);

        var taxToken = await GetAntiForgeryTokenAsync(client, "/Tax");
        using var taxForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = taxToken,
            ["PreviewMonthlyRent"] = "0",
            ["PreviewCity"] = "Pune",
            ["PreviewSec123"] = "150000",
            ["PreviewSec124OwnNps"] = "0",
            ["PreviewSec126Self"] = "0",
            ["PreviewSec126Parents"] = "0",
            ["PreviewHomeLoan"] = "0",
            ["PreviewSec133"] = "0",
            ["PreviewBonusAmount"] = "300000",
            ["PreviewOtherIncome"] = "0",
            ["PreviewTdsPaid"] = "0",
        });
        var taxResponse = await client.PostAsync("/Tax", taxForm);
        Assert.Equal(HttpStatusCode.OK, taxResponse.StatusCode);
        var taxHtml = await taxResponse.Content.ReadAsStringAsync();
        Assert.Contains("Add: Bonus / Variable Pay", taxHtml, StringComparison.Ordinal);
        Assert.Contains("3,00,000", taxHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"inhand-calculator\"", taxHtml, StringComparison.Ordinal);
        Assert.Contains("name=\"inhand-regime\"", taxHtml, StringComparison.Ordinal);
        Assert.Contains("Annual Bonus Payout", taxHtml, StringComparison.Ordinal);
        Assert.Contains("Less: Bonus Tax", taxHtml, StringComparison.Ordinal);
        Assert.Contains("Net Bonus In-Hand", taxHtml, StringComparison.Ordinal);
        Assert.Contains("Total Annual In-Hand", taxHtml, StringComparison.Ordinal);

        var dashboardHtml = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.Contains("Annual Bonus / Variable Pay", dashboardHtml, StringComparison.Ordinal);
        Assert.Contains("Bonus: ₹3,00,000", dashboardHtml, StringComparison.Ordinal);
        Assert.Contains("(Excl. Bonus)", dashboardHtml, StringComparison.Ordinal);

        var csv = await client.GetStringAsync("/Tax?handler=ExportCsv");
        Assert.Contains("Bonus / Variable Pay,300000,300000", csv, StringComparison.Ordinal);
    }

    private static async Task<string> GetAntiForgeryTokenAsync(HttpClient client, string route)
    {
        var html = await client.GetStringAsync(route);
        var match = AntiForgeryRegex().Match(html);
        Assert.True(match.Success, $"Could not find __RequestVerificationToken on {route}.");
        return match.Groups[1].Value;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiForgeryRegex();
}

public sealed class TaxPlannerWebFactory : WebApplicationFactory<Program>, IDisposable
{
    private readonly string _tempDataDir = Path.Combine(Path.GetTempPath(), $"taxplanner-webtests-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("TaxPlanner:DataDir", _tempDataDir);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDataDir))
            Directory.Delete(_tempDataDir, recursive: true);
    }
}
