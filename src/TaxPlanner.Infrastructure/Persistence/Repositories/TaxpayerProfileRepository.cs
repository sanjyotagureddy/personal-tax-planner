using TaxPlanner.Application.Abstractions;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence.Repositories;

internal sealed class TaxpayerProfileRepository(DbSession db, TimeProvider clock) : ITaxpayerProfileRepository
{
    public async Task<TaxpayerProfile> GetAsync(CancellationToken cancellationToken = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            """
            SELECT display_name, is_resident, age_bracket, is_government_employer, default_city,
                   is_gst_registered, is_qrmp_filer, is_special_category_state,
                   has_opted_out_to_old_regime, has_used_one_time_switch_back
            FROM taxpayer_profile WHERE id = 1
            """, cancellationToken: cancellationToken).ConfigureAwait(false);
        return row is null
            ? new TaxpayerProfile()
            : new TaxpayerProfile(
                DisplayName: string.IsNullOrWhiteSpace(row.DisplayName) ? "Primary Profile" : row.DisplayName,
                IsResident: row.IsResident != 0,
                AgeBracket: Enum.TryParse<AgeBracket>(row.AgeBracket, true, out var age) ? age : AgeBracket.Under60,
                IsGovernmentEmployer: row.IsGovernmentEmployer != 0,
                DefaultCity: string.IsNullOrWhiteSpace(row.DefaultCity) ? "Pune" : row.DefaultCity,
                IsGstRegistered: row.IsGstRegistered != 0,
                IsQrmpFiler: row.IsQrmpFiler != 0,
                IsSpecialCategoryState: row.IsSpecialCategoryState != 0,
                HasOptedOutToOldRegime: row.HasOptedOutToOldRegime != 0,
                HasUsedOneTimeSwitchBack: row.HasUsedOneTimeSwitchBack != 0);
    }

    public Task SaveAsync(TaxpayerProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return db.ExecuteAsync(
            """
            INSERT INTO taxpayer_profile (
                id, display_name, is_resident, age_bracket, is_government_employer, default_city,
                is_gst_registered, is_qrmp_filer, is_special_category_state,
                has_opted_out_to_old_regime, has_used_one_time_switch_back, updated_at_utc)
            VALUES (1, @DisplayName, @IsResident, @AgeBracket, @IsGovernmentEmployer, @DefaultCity,
                    @IsGstRegistered, @IsQrmpFiler, @IsSpecialCategoryState,
                    @HasOptedOutToOldRegime, @HasUsedOneTimeSwitchBack, @Now)
            ON CONFLICT(id) DO UPDATE SET
                display_name = excluded.display_name,
                is_resident = excluded.is_resident,
                age_bracket = excluded.age_bracket,
                is_government_employer = excluded.is_government_employer,
                default_city = excluded.default_city,
                is_gst_registered = excluded.is_gst_registered,
                is_qrmp_filer = excluded.is_qrmp_filer,
                is_special_category_state = excluded.is_special_category_state,
                has_opted_out_to_old_regime = excluded.has_opted_out_to_old_regime,
                has_used_one_time_switch_back = excluded.has_used_one_time_switch_back,
                updated_at_utc = excluded.updated_at_utc;
            """,
            new
            {
                DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName) ? "Primary Profile" : profile.DisplayName.Trim(),
                IsResident = profile.IsResident ? 1 : 0,
                AgeBracket = profile.AgeBracket.ToString(),
                IsGovernmentEmployer = profile.IsGovernmentEmployer ? 1 : 0,
                DefaultCity = string.IsNullOrWhiteSpace(profile.DefaultCity) ? "Pune" : profile.DefaultCity.Trim(),
                IsGstRegistered = profile.IsGstRegistered ? 1 : 0,
                IsQrmpFiler = profile.IsQrmpFiler ? 1 : 0,
                IsSpecialCategoryState = profile.IsSpecialCategoryState ? 1 : 0,
                HasOptedOutToOldRegime = profile.HasOptedOutToOldRegime ? 1 : 0,
                HasUsedOneTimeSwitchBack = profile.HasUsedOneTimeSwitchBack ? 1 : 0,
                Now = StorageFormat.Timestamp(clock),
            }, cancellationToken);
    }

    private sealed class Row
    {
        public string DisplayName { get; set; } = "Primary Profile";
        public long IsResident { get; set; } = 1;
        public string AgeBracket { get; set; } = "Under60";
        public long IsGovernmentEmployer { get; set; }
        public string DefaultCity { get; set; } = "Pune";
        public long IsGstRegistered { get; set; }
        public long IsQrmpFiler { get; set; }
        public long IsSpecialCategoryState { get; set; }
        public long HasOptedOutToOldRegime { get; set; }
        public long HasUsedOneTimeSwitchBack { get; set; }
    }
}
