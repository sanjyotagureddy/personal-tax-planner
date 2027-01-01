using TaxPlanner.Infrastructure.Persistence;
using TaxPlanner.Infrastructure.Persistence.Migrations;
using Microsoft.Extensions.Logging;

namespace TaxPlanner.Web.Infrastructure;

public static class PersonContext
{
    public const string CookieName = "taxplanner-person";
    public const string FormField = "__personId";
    public const string StoreKey = "TaxPlanner.PersonStore";
    public const string PersonKey = "TaxPlanner.Person";

    public static PersonStore Current(HttpContext context) =>
        (PersonStore)context.Items[PersonKey]!;

    public static async Task SelectAsync(HttpContext context, RequestDelegate next)
    {
        var catalog = context.RequestServices.GetRequiredService<PersonStoreCatalog>();
        var id = context.Request.Cookies[CookieName] ?? PersonStoreCatalog.DefaultPersonId;
        var person = await catalog.FindAsync(id, context.RequestAborted);
        if (person is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("Unknown person. Clear the person-selection cookie and reload.");
            return;
        }
        if (HttpMethods.IsPost(context.Request.Method) && context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var hasPerson = form.TryGetValue(FormField, out var postedPerson);
            if ((hasPerson && postedPerson != person.Id)
                || (!hasPerson && person.Id != PersonStoreCatalog.DefaultPersonId))
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                await context.Response.WriteAsync("The active person changed. Reload the page before saving.");
                return;
            }
        }
        var store = catalog.GetStore(person);
        context.Items[StoreKey] = store;
        context.Items[PersonKey] = person;
        await catalog.InitializeAsync(person, context.RequestServices.GetRequiredService<TimeProvider>(),
            context.RequestServices.GetRequiredService<ILogger<MigrationRunner>>(), context.RequestAborted);
        await next(context);
    }
}
