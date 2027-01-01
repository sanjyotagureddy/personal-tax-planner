using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class SalaryPeriodRepository(DbSession db) : ISalaryPeriodRepository
{
    private const string Columns = """
        id, tax_year, employer_name, start_date, end_date, is_previous_employer, pf_mode, pf_rate, gratuity_rate,
        min_wage_ratio, professional_tax_annual, basic, basket, hra, employer_pf, gratuity, employer_nps,
        employee_pf, other_cash, superannuation
        """;

    public async Task<List<PersistedSalaryPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM salary_periods WHERE tax_year = @taxYear ORDER BY start_date ASC, id ASC",
            new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => r.ToRecord())];
    }

    public async Task<long> SaveAsync(PersistedSalaryPeriod period, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        var args = new
        {
            period.Id,
            period.TaxYear,
            period.EmployerName,
            StartDate = StorageFormat.Format(period.StartDate),
            EndDate = StorageFormat.Format(period.EndDate),
            IsPreviousEmployer = period.IsPreviousEmployer ? 1 : 0,
            PfMode = period.PfMode.ToString(),
            PfRate = StorageFormat.Format(period.PfRate),
            GratuityRate = StorageFormat.Format(period.GratuityRate),
            MinWageRatio = StorageFormat.Format(period.MinWageRatio),
            ProfessionalTaxAnnual = StorageFormat.Format(period.ProfessionalTaxAnnual),
            Basic = StorageFormat.Format(period.Basic),
            Basket = StorageFormat.Format(period.Basket),
            Hra = StorageFormat.Format(period.Hra),
            EmployerPf = StorageFormat.Format(period.EmployerPf),
            Gratuity = StorageFormat.Format(period.Gratuity),
            EmployerNps = StorageFormat.Format(period.EmployerNps),
            EmployeePf = StorageFormat.Format(period.EmployeePf),
            OtherCash = StorageFormat.Format(period.OtherCash),
            Superannuation = StorageFormat.Format(period.Superannuation),
        };

        if (period.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE salary_periods SET
                    employer_name = @EmployerName, start_date = @StartDate, end_date = @EndDate, is_previous_employer = @IsPreviousEmployer,
                    pf_mode = @PfMode, pf_rate = @PfRate, gratuity_rate = @GratuityRate, min_wage_ratio = @MinWageRatio,
                    professional_tax_annual = @ProfessionalTaxAnnual, basic = @Basic, basket = @Basket, hra = @Hra,
                    employer_pf = @EmployerPf, gratuity = @Gratuity, employer_nps = @EmployerNps, employee_pf = @EmployeePf,
                    other_cash = @OtherCash, superannuation = @Superannuation
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return period.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO salary_periods (
                tax_year, employer_name, start_date, end_date, is_previous_employer, pf_mode, pf_rate, gratuity_rate,
                min_wage_ratio, professional_tax_annual, basic, basket, hra, employer_pf, gratuity, employer_nps,
                employee_pf, other_cash, superannuation)
            VALUES (
                @TaxYear, @EmployerName, @StartDate, @EndDate, @IsPreviousEmployer, @PfMode, @PfRate, @GratuityRate,
                @MinWageRatio, @ProfessionalTaxAnnual, @Basic, @Basket, @Hra, @EmployerPf, @Gratuity, @EmployerNps,
                @EmployeePf, @OtherCash, @Superannuation);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM salary_periods WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string EmployerName { get; set; } = "";
        public string StartDate { get; set; } = "";
        public string? EndDate { get; set; }
        public long IsPreviousEmployer { get; set; }
        public string PfMode { get; set; } = "";
        public string PfRate { get; set; } = "0";
        public string GratuityRate { get; set; } = "0";
        public string MinWageRatio { get; set; } = "0";
        public string ProfessionalTaxAnnual { get; set; } = "0";
        public string Basic { get; set; } = "0";
        public string Basket { get; set; } = "0";
        public string Hra { get; set; } = "0";
        public string EmployerPf { get; set; } = "0";
        public string Gratuity { get; set; } = "0";
        public string EmployerNps { get; set; } = "0";
        public string EmployeePf { get; set; } = "0";
        public string OtherCash { get; set; } = "0";
        public string Superannuation { get; set; } = "0";

        public PersistedSalaryPeriod ToRecord() => new(
            Id, TaxYear, EmployerName,
            StorageFormat.ParseDate(StartDate), StorageFormat.ParseNullableDate(EndDate),
            IsPreviousEmployer != 0,
            Enum.Parse<PfCalculationMode>(PfMode, ignoreCase: true),
            StorageFormat.ParseDecimal(PfRate), StorageFormat.ParseDecimal(GratuityRate), StorageFormat.ParseDecimal(MinWageRatio),
            StorageFormat.ParseDecimal(ProfessionalTaxAnnual), StorageFormat.ParseDecimal(Basic), StorageFormat.ParseDecimal(Basket),
            StorageFormat.ParseDecimal(Hra), StorageFormat.ParseDecimal(EmployerPf), StorageFormat.ParseDecimal(Gratuity),
            StorageFormat.ParseDecimal(EmployerNps), StorageFormat.ParseDecimal(EmployeePf), StorageFormat.ParseDecimal(OtherCash),
            StorageFormat.ParseDecimal(Superannuation));
    }
}

internal sealed class RentPeriodRepository(DbSession db) : IRentPeriodRepository
{
    public async Task<List<PersistedRentPeriod>> ListAsync(string taxYear, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            """
            SELECT id, tax_year, start_date, end_date, city, monthly_rent, landlord_relationship, landlord_pan_available, documentation_status
            FROM rent_periods WHERE tax_year = @taxYear ORDER BY start_date ASC, id ASC
            """, new { taxYear }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedRentPeriod(
            r.Id, r.TaxYear, StorageFormat.ParseDate(r.StartDate), StorageFormat.ParseDate(r.EndDate), r.City,
            StorageFormat.ParseDecimal(r.MonthlyRent),
            StorageCodes.Parse(r.LandlordRelationship, LandlordRelationship.Unspecified),
            r.LandlordPanAvailable != 0,
            StorageCodes.Parse(r.DocumentationStatus, ProofStatus.NotStarted)))];
    }

    public async Task<long> SaveAsync(PersistedRentPeriod period, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(period);
        var args = new
        {
            period.Id,
            period.TaxYear,
            StartDate = StorageFormat.Format(period.StartDate),
            EndDate = StorageFormat.Format(period.EndDate),
            period.City,
            MonthlyRent = StorageFormat.Format(period.MonthlyRent),
            LandlordRelationship = StorageCodes.ToCode(period.LandlordRelationship),
            LandlordPanAvailable = period.LandlordPanAvailable ? 1 : 0,
            DocumentationStatus = StorageCodes.ToCode(period.DocumentationStatus),
        };

        if (period.Id > 0)
        {
            await db.ExecuteAsync(
                """
                UPDATE rent_periods SET start_date = @StartDate, end_date = @EndDate, city = @City, monthly_rent = @MonthlyRent,
                    landlord_relationship = @LandlordRelationship, landlord_pan_available = @LandlordPanAvailable,
                    documentation_status = @DocumentationStatus
                WHERE id = @Id AND tax_year = @TaxYear
                """, args, cancellationToken).ConfigureAwait(false);
            return period.Id;
        }

        return await db.ExecuteScalarAsync<long>(
            """
            INSERT INTO rent_periods (tax_year, start_date, end_date, city, monthly_rent, landlord_relationship, landlord_pan_available, documentation_status)
            VALUES (@TaxYear, @StartDate, @EndDate, @City, @MonthlyRent, @LandlordRelationship, @LandlordPanAvailable, @DocumentationStatus);
            SELECT last_insert_rowid();
            """, args, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        db.ExecuteAsync("DELETE FROM rent_periods WHERE id = @id", new { id }, cancellationToken);

    private sealed class Row
    {
        public long Id { get; set; }
        public string TaxYear { get; set; } = "";
        public string StartDate { get; set; } = "";
        public string EndDate { get; set; } = "";
        public string City { get; set; } = "";
        public string MonthlyRent { get; set; } = "0";
        public string LandlordRelationship { get; set; } = "";
        public long LandlordPanAvailable { get; set; }
        public string DocumentationStatus { get; set; } = "";
    }
}