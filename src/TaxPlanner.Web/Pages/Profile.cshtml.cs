using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Application;
using TaxPlanner.Application.Abstractions;
using TaxPlanner.Application.Features.Profile;
using TaxPlanner.Domain;

namespace TaxPlanner.Web.Pages;

public sealed class ProfileModel(
    IQueryHandler<GetTaxpayerProfileQuery, TaxpayerProfile> getProfile,
    ICommandHandler<UpdateTaxpayerProfileCommand, Result> updateProfile) : PageModel
{
    public TaxpayerProfile Profile { get; private set; } = new();

    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        Profile = await getProfile.HandleAsync(new GetTaxpayerProfileQuery(), cancellationToken);

    public async Task<IActionResult> OnPostAsync(
        string displayName,
        bool isResident,
        AgeBracket ageBracket,
        bool isGovernmentEmployer,
        string defaultCity,
        bool isGstRegistered,
        bool isQrmpFiler,
        bool isSpecialCategoryState,
        bool hasOptedOutToOldRegime,
        bool hasUsedOneTimeSwitchBack,
        CancellationToken cancellationToken)
    {
        var updated = new TaxpayerProfile(
            DisplayName: string.IsNullOrWhiteSpace(displayName) ? "Primary Profile" : displayName.Trim(),
            IsResident: isResident,
            AgeBracket: ageBracket,
            IsGovernmentEmployer: isGovernmentEmployer,
            DefaultCity: string.IsNullOrWhiteSpace(defaultCity) ? "Pune" : defaultCity.Trim(),
            IsGstRegistered: isGstRegistered,
            IsQrmpFiler: isQrmpFiler,
            IsSpecialCategoryState: isSpecialCategoryState,
            HasOptedOutToOldRegime: hasOptedOutToOldRegime,
            HasUsedOneTimeSwitchBack: hasUsedOneTimeSwitchBack);

        await updateProfile.HandleAsync(new UpdateTaxpayerProfileCommand(updated), cancellationToken);
        TempData["StatusMessage"] = "Personal profile saved — applies across all tax years.";
        return RedirectToPage();
    }
}
