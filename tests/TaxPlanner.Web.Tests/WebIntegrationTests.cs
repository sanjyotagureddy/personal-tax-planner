using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TaxPlanner.Infrastructure.Persistence;

namespace TaxPlanner.Web.Tests;

/// <summary>End-to-end WebApplicationFactory smoke tests across every MPA route, CSV export, validation and PRG redirect.</summary>
public sealed partial class WebIntegrationTests : IClassFixture<TaxPlannerWebFactory>
{
    private readonly TaxPlannerWebFactory _factory;

    public WebIntegrationTests(TaxPlannerWebFactory factory) => _factory = factory;

    [Theory]
    [InlineData("/")]
    [InlineData("/Profile")]
    [InlineData("/People")]
    [InlineData("/Rental")]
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

        using var scopedPreview = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = taxToken,
            ["PreviewCity"] = "Pune",
            ["PreviewBonusAmount"] = "300000",
            ["IncludeSalary"] = "false",
            ["IncludeConsulting"] = "true",
            ["IncludeCapitalGains"] = "true",
            ["IncludeOtherIncome"] = "true",
        });
        var scopedResponse = await client.PostAsync("/Tax?handler=Preview", scopedPreview);
        Assert.Equal(HttpStatusCode.OK, scopedResponse.StatusCode);
        var scopedHtml = await scopedResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("id=\"inhand-calculator\"", scopedHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("take-home:", scopedHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("id=\"inhand-calculator\"", await client.GetStringAsync("/Tax"), StringComparison.Ordinal);
    }

    private static async Task<string> GetAntiForgeryTokenAsync(HttpClient client, string route)
    {
        var html = await client.GetStringAsync(route);
        var match = AntiForgeryRegex().Match(html);
        Assert.True(match.Success, $"Could not find __RequestVerificationToken on {route}.");
        return match.Groups[1].Value;
    }

    [Fact]
    public async Task People_NewPersonHasIsolatedRentalRecordsAndRejectsStaleForms()
    {
        using var client = _factory.CreateClient();
        using var originalClient = _factory.CreateClient();
        var name = $"Test person {Guid.NewGuid():N}";
        var originalSettingsToken = await GetAntiForgeryTokenAsync(originalClient, "/Settings");
        using var originalYear = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = originalSettingsToken,
            ["__personId"] = "default",
            ["taxYear"] = "2026-27",
        });
        Assert.Equal(HttpStatusCode.OK,
            (await originalClient.PostAsync("/Settings?handler=SetActiveTaxYear", originalYear)).StatusCode);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TaxPlanner.Application.Abstractions.IOtherIncomeRepository>()
                .SaveAsync(new TaxPlanner.Application.PersistedOtherIncome(
                    0, "2026-27", TaxPlanner.Domain.OtherIncomeType.SavingsInterest,
                    new DateOnly(2027, 3, 31), 12345m, Description: name + " original income"));
        }
        var token = await GetAntiForgeryTokenAsync(client, "/People");
        using var add = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["__personId"] = "default",
            ["name"] = name,
        });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/People?handler=Add", add)).StatusCode);
        var person = (await _factory.Services.GetRequiredService<PersonStoreCatalog>().ListAsync())
            .Single(p => p.Name == name);
        var settingsToken = await GetAntiForgeryTokenAsync(client, "/Settings");
        using var year = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = settingsToken,
            ["__personId"] = person.Id,
            ["taxYear"] = "2026-27",
        });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/Settings?handler=SetActiveTaxYear", year)).StatusCode);
        var rentalToken = await GetAntiForgeryTokenAsync(client, "/Rental");
        Assert.DoesNotContain(name + " original income", await client.GetStringAsync("/Investments"), StringComparison.Ordinal);
        using var rental = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = rentalToken, ["__personId"] = person.Id,
            ["Input.Description"] = name + " property", ["Input.Date"] = "2027-03-31",
            ["Input.GrossAnnualValue"] = "960000", ["Input.MunicipalTaxesPaid"] = "60000",
            ["Input.LoanInterest"] = "100000", ["Input.OwnershipPercent"] = "50",
            ["Input.TdsDeducted"] = "4000",
        });
        var saved = await client.PostAsync("/Rental?handler=Save", rental);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var savedHtml = await saved.Content.ReadAsStringAsync();
        Assert.Contains(name + " property", savedHtml, StringComparison.Ordinal);
        Assert.Contains("2,65,000", savedHtml, StringComparison.Ordinal);
        Assert.Contains("name=\"__personId\"", savedHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"rental-modal\"", savedHtml, StringComparison.Ordinal);
        Assert.Contains("onclick=\"openRentalModal(this)\"", savedHtml, StringComparison.Ordinal);
        Assert.Contains("Annual rental income and deductions breakdown", savedHtml, StringComparison.Ordinal);
        var investmentsHtml = await client.GetStringAsync("/Investments");
        Assert.Contains(name + " property", investmentsHtml, StringComparison.Ordinal);
        Assert.Contains("2,65,000", investmentsHtml, StringComparison.Ordinal);
        var otherIncomeKpi = OtherIncomeKpiRegex().Match(investmentsHtml);
        Assert.True(otherIncomeKpi.Success);
        Assert.Equal("₹0", WebUtility.HtmlDecode(otherIncomeKpi.Groups[1].Value));
        var rentalOnlyTax = await client.GetStringAsync("/Tax");
        Assert.Contains("2,65,000", rentalOnlyTax, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"inhand-calculator\"", rentalOnlyTax, StringComparison.Ordinal);
        Assert.DoesNotContain("Est. Monthly Take-Home", await client.GetStringAsync("/"), StringComparison.Ordinal);
        var propertyId = RentalIdRegex().Match(savedHtml).Groups[1].Value;
        Assert.NotEmpty(propertyId);
        using var update = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = rentalToken, ["__personId"] = person.Id,
            ["Input.Id"] = propertyId, ["Input.Description"] = name + " property",
            ["Input.Date"] = "2027-03-31", ["Input.GrossAnnualValue"] = "1100000",
            ["Input.MunicipalTaxesPaid"] = "60000", ["Input.LoanInterest"] = "100000",
            ["Input.OwnershipPercent"] = "50", ["Input.TdsDeducted"] = "4000",
        });
        var updatedHtml = await (await client.PostAsync("/Rental?handler=Save", update)).Content.ReadAsStringAsync();
        Assert.Contains("3,14,000", updatedHtml, StringComparison.Ordinal);
        Assert.Single(RentalIdRegex().Matches(updatedHtml).Cast<Match>());
        using var invalid = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = rentalToken, ["__personId"] = person.Id,
            ["Input.Description"] = name + " invalid property", ["Input.Date"] = "2027-03-31",
            ["Input.GrossAnnualValue"] = "120000", ["Input.OwnershipPercent"] = "0",
        });
        var invalidHtml = await (await client.PostAsync("/Rental?handler=Save", invalid)).Content.ReadAsStringAsync();
        Assert.Contains("document.getElementById('rental-modal').showModal();", invalidHtml, StringComparison.Ordinal);
        Assert.Contains(name + " invalid property", invalidHtml, StringComparison.Ordinal);
        Assert.DoesNotContain(name + " property", await originalClient.GetStringAsync("/Rental"), StringComparison.Ordinal);

        using var stale = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = rentalToken, ["__personId"] = "default",
        });
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/Rental?handler=Save", stale)).StatusCode);
        using var unscoped = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = rentalToken,
        });
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/Rental?handler=Save", unscoped)).StatusCode);

        using var switchBack = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = rentalToken, ["__personId"] = person.Id, ["personId"] = "default",
        });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/People?handler=Switch", switchBack)).StatusCode);
        Assert.DoesNotContain(name + " property", await client.GetStringAsync("/Rental"), StringComparison.Ordinal);
        Assert.Contains(name + " original income", await client.GetStringAsync("/Investments"), StringComparison.Ordinal);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiForgeryRegex();

    [GeneratedRegex("data-id=\"([0-9]+)\"")]
    private static partial Regex RentalIdRegex();

    [GeneratedRegex("Other Income \\(Interest / Dividends\\)</div>\\s*<div class=\"kpi-value\">([^<]+)</div>")]
    private static partial Regex OtherIncomeKpiRegex();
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
