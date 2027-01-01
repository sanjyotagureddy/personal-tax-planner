using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class SalaryComponentRepository(DbSession db) : ISalaryComponentRepository
{
    public async Task<List<PersistedSalaryComponent>> ListByPeriodAsync(long salaryPeriodId, CancellationToken cancellationToken = default)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT id, salary_period_id, code, label, annual_amount, sort_order FROM salary_components WHERE salary_period_id = @salaryPeriodId ORDER BY sort_order ASC, id ASC",
            new { salaryPeriodId }, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new PersistedSalaryComponent(
            r.Id,
            r.SalaryPeriodId,
            Enum.TryParse<SalaryComponentCode>(r.Code, true, out var code) ? code : SalaryComponentCode.OtherCash,
            r.Label,
            StorageFormat.ParseDecimal(r.AnnualAmount),
            (int)r.SortOrder))];
    }

    public async Task ReplaceForPeriodAsync(long salaryPeriodId, IReadOnlyList<PersistedSalaryComponent> components, CancellationToken cancellationToken = default)
    {
        await db.ExecuteAsync("DELETE FROM salary_components WHERE salary_period_id = @salaryPeriodId", new { salaryPeriodId }, cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < components.Count; i++)
        {
            var c = components[i];
            await db.ExecuteAsync(
                """
                INSERT INTO salary_components (salary_period_id, code, label, annual_amount, sort_order)
                VALUES (@SalaryPeriodId, @Code, @Label, @AnnualAmount, @SortOrder)
                """,
                new
                {
                    SalaryPeriodId = salaryPeriodId,
                    Code = c.Code.ToString(),
                    Label = c.Label.Trim(),
                    AnnualAmount = StorageFormat.Format(c.AnnualAmount),
                    SortOrder = i,
                }, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public long SalaryPeriodId { get; set; }
        public string Code { get; set; } = "";
        public string Label { get; set; } = "";
        public string AnnualAmount { get; set; } = "0";
        public long SortOrder { get; set; }
    }
}
