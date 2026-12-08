using Common.Custom;
using FluentAssertions;
using Xunit;

namespace Unit.Tests.Pages.Admin;

public class GovUkMarkdownTests
{
    [Fact]
    public void ToGovUkHtml_NullMarkdown_ReturnsEmptyString()
    {
        var result = GovUkMarkdown.ToGovUkHtml(null);

        result.Should().BeEmpty();
    }

    [Fact]
    public void ToGovUkHtml_Paragraph_AddsGovUkBodyClass()
    {
        var result = GovUkMarkdown.ToGovUkHtml("Hello world");

        result.Should().Contain("<p class=\"govuk-body\">Hello world</p>");
    }

    [Fact]
    public void ToGovUkHtml_OrdinaryLink_AddsGovUkLinkClass()
    {
        var result = GovUkMarkdown.ToGovUkHtml("[GOV.UK](https://www.gov.uk)");

        result.Should().Contain("class=\"govuk-link\"");
        result.Should().Contain("href=\"https://www.gov.uk\"");
        result.Should().NotContain("govuk-button");
    }

    [Fact]
    public void ToGovUkHtml_ButtonLink_KeepsGovUkButtonClassOnly()
    {
        var result = GovUkMarkdown.ToGovUkHtml("<a href=\"/start\" class=\"govuk-button\">Start now</a>");

        result.Should().Contain("class=\"govuk-button\"");
        result.Should().NotContain("govuk-link");
    }

    [Fact]
    public void ToGovUkHtml_MixedDocument_AssignsClassesPerAnchor()
    {
        var markdown = "<a href=\"/start\" class=\"govuk-button\">Start now</a>\n\n[Read more](https://www.gov.uk)";

        var result = GovUkMarkdown.ToGovUkHtml(markdown);

        result.Should().Contain("<a href=\"/start\" class=\"govuk-button\">Start now</a>");
        result.Should().Contain("<a href=\"https://www.gov.uk\" class=\"govuk-link\">Read more</a>");
    }

    [Fact]
    public void ToGovUkHtml_AnchorWithoutPermittedClass_DoesNotDuplicateClassAttribute()
    {
        var result = GovUkMarkdown.ToGovUkHtml("<a href=\"/x\" class=\"not-allowed\">Link</a>");

        result.Should().Contain("<a href=\"/x\" class=\"govuk-link\">Link</a>");
        result.Should().NotContain("not-allowed");
    }

    [Fact]
    public void ToGovUkHtml_AnchorWithPermittedAndDisallowedClasses_PreservesPermittedClass()
    {
        var result = GovUkMarkdown.ToGovUkHtml("<a href=\"/x\" class=\"govuk-button other\">Link</a>");

        result.Should().Contain("<a href=\"/x\" class=\"govuk-button\">Link</a>");
        result.Should().NotContain("other");
        result.Should().NotContain("govuk-link");
    }

    [Fact]
    public void ToGovUkHtml_Lists_AddGovUkListClasses()
    {
        var result = GovUkMarkdown.ToGovUkHtml("- one\n- two\n\n1. first");

        result.Should().Contain("<ul class=\"govuk-list govuk-list--bullet\">");
        result.Should().Contain("<ol class=\"govuk-list govuk-list--number\">");
    }

    [Fact]
    public void ToGovUkHtml_Headings_AddGovUkHeadingClasses()
    {
        var result = GovUkMarkdown.ToGovUkHtml("# Title\n\n## Subtitle\n\n### Section");

        result.Should().Contain("<h1 class=\"govuk-heading-xl\">Title</h1>");
        result.Should().Contain("<h2 class=\"govuk-heading-l\">Subtitle</h2>");
        result.Should().Contain("<h3 class=\"govuk-heading-m\">Section</h3>");
    }

    [Fact]
    public void ToGovUkHtml_ScriptTags_AreRemoved()
    {
        var result = GovUkMarkdown.ToGovUkHtml("<script>alert('x')</script>Safe");

        result.Should().NotContain("<script");
        result.Should().Contain("Safe");
    }
}
