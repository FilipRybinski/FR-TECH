using System.Text;
using Mailer.Infrastructure.Mailbox.Rendering;

namespace FrTech.Mailer.Tests.Unit;

public class MinimalHtmlEncoderTests
{
    private readonly MinimalHtmlEncoder _encoder = new();

    [Fact]
    public void Escapes_html_characters_and_keeps_polish_letters_and_link_parameters()
    {
        var output = new StringWriter();

        _encoder.Encode("<a href=\"x?y=1&z='2'\">Zażółć</a>", output);

        Assert.Equal("&lt;a href=&quot;x?y=1&amp;z=&#39;2&#39;&quot;&gt;Zażółć&lt;/a&gt;", output.ToString());
    }

    [Fact]
    public void Writes_nothing_for_a_missing_value()
    {
        var output = new StringWriter();

        _encoder.Encode((string?)null, output);
        _encoder.Encode((StringBuilder?)null, output);

        Assert.Equal(string.Empty, output.ToString());
    }
}
