using Microsoft.AspNetCore.Razor.TagHelpers;

namespace TaxPlanner.Web.Infrastructure;

[HtmlTargetElement("form", Attributes = "method")]
public sealed class PersonFormTagHelper(IHttpContextAccessor accessor) : TagHelper
{
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (string.Equals(output.Attributes["method"]?.Value?.ToString(), "post", StringComparison.OrdinalIgnoreCase)
            && accessor.HttpContext is { } http && http.Items[PersonContext.PersonKey] is not null)
        {
            output.PostContent.AppendHtml(
                $"<input type=\"hidden\" name=\"{PersonContext.FormField}\" value=\"{PersonContext.Current(http).Id}\" />");
        }
    }
}
