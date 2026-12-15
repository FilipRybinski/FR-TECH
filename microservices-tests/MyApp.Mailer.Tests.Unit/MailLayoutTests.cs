using System.Text.RegularExpressions;
using Mailer.Infrastructure.Mailbox.Rendering;

namespace MyApp.Mailer.Tests.Unit;

/// <summary>
/// The layout has to survive clients that ignore the &lt;style&gt; block (and so every media query): there the inline
/// styles alone must fit a 320 px screen, so no element may be pinned to a width wider than that.
/// </summary>
public partial class MailLayoutTests
{
    private const int NarrowScreen = 320;

    private static IEnumerable<string> ResourceNames() =>
        typeof(HandlebarsEmailTemplateRenderer).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("Mailer.Templates.", StringComparison.Ordinal) && name.EndsWith(".html", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    public static TheoryData<string> Templates()
    {
        var data = new TheoryData<string>();
        foreach (var name in ResourceNames())
        {
            data.Add(name);
        }

        return data;
    }

    private static string Read(string resource)
    {
        using var stream = typeof(HandlebarsEmailTemplateRenderer).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void The_templates_are_found()
    {
        // Guards the theory below: a renamed resource prefix must not make it pass on an empty list.
        Assert.True(ResourceNames().Count() >= 10);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void No_inline_style_pins_an_element_wider_than_a_narrow_screen(string resource)
    {
        var html = Read(resource);

        var fixedWidths = FixedPixelWidth().Matches(html).Select(m => int.Parse(m.Groups[1].Value)).Where(w => w > NarrowScreen).ToList();

        Assert.True(fixedWidths.Count == 0, $"{resource} fixes a width of {string.Join(", ", fixedWidths)} px");
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void The_outer_container_is_fluid_with_a_ceiling_and_the_page_declares_a_viewport(string resource)
    {
        var html = Read(resource);

        Assert.Contains("name=\"viewport\"", html);
        Assert.Matches("class=\"container\"[^>]*style=\"width:100%;max-width:600px\"", html);
        // A long address or link must wrap inside the card instead of widening the page.
        Assert.Matches("class=\"card\"[^>]*overflow-wrap:anywhere", html);
    }

    [GeneratedRegex(@"(?<![-\w])width\s*:\s*(\d+)px", RegexOptions.IgnoreCase)]
    private static partial Regex FixedPixelWidth();
}
