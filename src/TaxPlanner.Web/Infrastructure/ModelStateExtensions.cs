using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace TaxPlanner.Web.Infrastructure;

internal static class ModelStateExtensions
{
    public static string FirstErrorMessage(this ModelStateDictionary modelState) =>
        modelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid input value." : e.ErrorMessage)
            .FirstOrDefault() ?? "Please check the highlighted input values.";

    public static bool IsPrefixValid(this ModelStateDictionary modelState, string prefix)
    {
        var dotPrefix = prefix + ".";
        return !modelState
            .Where(kvp => string.Equals(kvp.Key, prefix, StringComparison.OrdinalIgnoreCase)
                || kvp.Key.StartsWith(dotPrefix, StringComparison.OrdinalIgnoreCase))
            .Any(kvp => kvp.Value?.ValidationState == ModelValidationState.Invalid);
    }

    public static string FirstErrorForPrefix(this ModelStateDictionary modelState, string prefix)
    {
        var dotPrefix = prefix + ".";
        return modelState
            .Where(kvp => string.Equals(kvp.Key, prefix, StringComparison.OrdinalIgnoreCase)
                || kvp.Key.StartsWith(dotPrefix, StringComparison.OrdinalIgnoreCase))
            .SelectMany(kvp => kvp.Value?.Errors ?? [])
            .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid input value." : e.ErrorMessage)
            .FirstOrDefault() ?? "Please check the highlighted input values.";
    }
}
