using Notification.Application.Services;
using Notification.Core.Configuration;

namespace FrTech.Notification.Tests.Unit;

public class EmailLinkTests
{
    private static readonly NotificationConfiguration Configuration = new() { FrontendBaseUrl = "https://fr-tech.pl/" };

    [Theory]
    [InlineData("/app/photo-drop", "https://fr-tech.pl/app/photo-drop")]
    [InlineData(null, "https://fr-tech.pl/app/messages")]
    [InlineData("https://example.com/news", "https://example.com/news")]
    public void Button_link_is_an_https_url(string? link, string expected) =>
        Assert.Equal(expected, NotificationEmailService.CtaUrl(Configuration, link));
}
