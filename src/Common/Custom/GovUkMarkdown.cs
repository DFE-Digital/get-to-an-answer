using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;
using Markdig;

namespace Common.Custom;

public static class GovUkMarkdown
{
    private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    private static readonly HtmlParser HtmlParser = new();

    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();

        // Allow the div element and the class attribute, if they aren't already allowed
        sanitizer.AllowedAttributes.Add("class");

        // Only permit this specific CSS class, so other classes are still stripped
        sanitizer.AllowedClasses.Add("govuk-inset-text");
        sanitizer.AllowedClasses.Add("govuk-button");
        sanitizer.AllowedTags.Add("details");
        sanitizer.AllowedTags.Add("summary");
        sanitizer.AllowedClasses.Add("govuk-details");
        sanitizer.AllowedClasses.Add("govuk-details__summary");
        sanitizer.AllowedClasses.Add("govuk-details__summary-text");
        sanitizer.AllowedClasses.Add("govuk-details__text");
       

        return sanitizer;
    }
    public static string ToGovUkHtml(string? markdown)
    {   
        if (markdown == null)
            return string.Empty;

        var html = Markdown.ToHtml(markdown ?? string.Empty, Pipeline);       
        
        // sanitize first
        var safe = Sanitizer.Sanitize(html);

        safe = AddLinkClasses(safe);

        return safe
            .Replace("<p>", "<p class=\"govuk-body\">")
            .Replace("<ul>", "<ul class=\"govuk-list govuk-list--bullet\">")
            .Replace("<ol>", "<ol class=\"govuk-list govuk-list--number\">")
            .Replace("<h1>", "<h1 class=\"govuk-heading-xl\">")
            .Replace("<h2>", "<h2 class=\"govuk-heading-l\">")
            .Replace("<h3>", "<h3 class=\"govuk-heading-m\">");
    }

    private static string AddLinkClasses(string html)
    {
        var document = HtmlParser.ParseDocument(html);

        document.QuerySelectorAll("a")
            .Where(anchor => !anchor.ClassList.Contains("govuk-button") && !anchor.ClassList.Contains("govuk-link"))
            .ToList()
            .ForEach(anchor => anchor.ClassList.Add("govuk-link"));

        return document.Body?.InnerHtml ?? string.Empty;
    }
}