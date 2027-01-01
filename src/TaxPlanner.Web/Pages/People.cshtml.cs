using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaxPlanner.Infrastructure.Persistence;
using TaxPlanner.Web.Infrastructure;

namespace TaxPlanner.Web.Pages;

public sealed class PeopleModel(PersonStoreCatalog catalog) : PageModel
{
    public List<PersonStore> People { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        People = await catalog.ListAsync(cancellationToken);

    public async Task<IActionResult> OnPostAddAsync(string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            TempData["ErrorMessage"] = "Enter a person name of 1 to 100 characters.";
            return RedirectToPage();
        }
        var person = await catalog.AddAsync(name, cancellationToken);
        Select(person.Id);
        return RedirectToPage("/Profile");
    }

    public async Task<IActionResult> OnPostSwitchAsync(string personId, CancellationToken cancellationToken)
    {
        if (await catalog.FindAsync(personId, cancellationToken) is null)
            return BadRequest("Person not found.");
        Select(personId);
        return RedirectToPage("/Index");
    }

    public async Task<IActionResult> OnPostRenameAsync(string personId, string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            TempData["ErrorMessage"] = "Enter a person name of 1 to 100 characters.";
            return RedirectToPage();
        }
        if (await catalog.FindAsync(personId, cancellationToken) is null)
            return BadRequest("Person not found.");
        await catalog.RenameAsync(personId, name, cancellationToken);
        return RedirectToPage();
    }

    private void Select(string id) => Response.Cookies.Append(PersonContext.CookieName, id, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = Request.IsHttps,
        IsEssential = true,
        MaxAge = TimeSpan.FromDays(365),
    });
}
