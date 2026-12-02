using Ganss.Xss;
using Markdig;

namespace DayDropCal.Core;

public static class RichText
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();
    private static readonly MarkdownPipeline InvitationPipeline = new MarkdownPipelineBuilder().DisableHtml().UseAutoLinks().Build();

    // Limited formatting, not arbitrary HTML. Photos and external URLs are separate authorized blocks.
    public static string? Render(string text, string? format, bool invitation = false)
    {
        if (format != "markdown") return null;
        var sanitizer = new HtmlSanitizer { KeepChildNodes = true };
        sanitizer.AllowedTags.Clear();
        foreach (var tag in new[] { "p", "strong", "em", "b", "i", "h1", "h2", "h3", "h4", "ul", "ol", "li", "blockquote", "br", "code", "pre", "hr" })
            sanitizer.AllowedTags.Add(tag);
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedCssProperties.Clear();
        sanitizer.AllowedSchemes.Clear();
        // Invitations may include clickable links, unlike calendar message blocks.
        // Raw HTML, images, scripts, event handlers and unsafe URL schemes remain excluded.
        if (invitation)
        {
            sanitizer.AllowedTags.Add("a");
            sanitizer.AllowedAttributes.Add("href");
            sanitizer.AllowedSchemes.Add("https");
            sanitizer.AllowedSchemes.Add("http");
        }
        return sanitizer.Sanitize(Markdown.ToHtml(text, invitation ? InvitationPipeline : Pipeline));
    }
}
