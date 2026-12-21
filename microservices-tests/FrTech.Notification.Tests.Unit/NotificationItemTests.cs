using Notification.Application.Mapping;
using Notification.Core.Entities;
using Notification.Core.Enums;
using Shared.Core.Localization;

namespace FrTech.Notification.Tests.Unit;

public class NotificationItemTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 10, 40, 0, DateTimeKind.Utc);

    [Fact]
    public void Admin_notification_is_personal()
    {
        using var _ = LanguageScope.Use("pl");
        var dto = NotificationItem.CreateDirect(Guid.CreateVersion7(), "Tytuł", "Treść", null, Guid.CreateVersion7(), Now).ToDto();

        Assert.Equal("admin", dto.Type);
        Assert.Equal("user", dto.Audience);
        Assert.Equal("Administrator", dto.Label);
    }

    [Fact]
    public void Announcement_is_public()
    {
        using var _ = LanguageScope.Use("pl");
        var dto = NotificationItem.CreateAnnouncement(NotificationType.Update, "Nowa wersja", "Opis", " ", null, null, Now).ToDto();

        Assert.Equal("public", dto.Audience);
        Assert.Equal("Aktualizacja", dto.Label);
        Assert.Null(dto.Link);
    }

    [Fact]
    public void Label_follows_the_language_but_titles_do_not()
    {
        var announcement = NotificationItem.CreateAnnouncement(NotificationType.Update, "Wersja 2.0", "Opis", null, null, null, Now);

        using (LanguageScope.Use("en"))
        {
            Assert.Equal("Update", announcement.ToDto().Label);
            // Titles written by people are not translated.
            Assert.Equal("Wersja 2.0", announcement.ToDto().Title);
        }

        using (LanguageScope.Use("pl-PL"))
        {
            Assert.Equal("Aktualizacja", announcement.ToDto().Label);
        }
    }

    [Fact]
    public void Created_at_is_returned_as_utc()
    {
        var unspecified = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified);
        Assert.Equal(DateTimeKind.Utc, NotificationMapping.AsUtc(unspecified).Kind);
    }

    [Theory]
    [InlineData(null, NotificationFilter.All)]
    [InlineData("ALL", NotificationFilter.All)]
    [InlineData("updates", NotificationFilter.Updates)]
    [InlineData(" Messages ", NotificationFilter.Messages)]
    [InlineData("foo", null)]
    public void Filter_parsing(string? value, NotificationFilter? expected) =>
        Assert.Equal(expected, NotificationMapping.ParseFilter(value));
}
