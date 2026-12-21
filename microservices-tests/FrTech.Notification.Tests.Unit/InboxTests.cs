using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Notification.Application.Mapping;
using Notification.Application.Queries;
using Notification.Core.Configuration;
using Notification.Core.DTO;
using Notification.Core.Enums;
using Notification.Core.Exceptions;

namespace FrTech.Notification.Tests.Unit;

public class InboxStatusTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("all")]
    [InlineData("ALL")]
    public void All_is_the_default(string? status) => Assert.False(NotificationMapping.ParseInboxUnreadOnly(status));

    [Theory]
    [InlineData("unread")]
    [InlineData("Unread")]
    [InlineData(" UNREAD ")]
    public void Unread_is_case_insensitive(string status) => Assert.True(NotificationMapping.ParseInboxUnreadOnly(status));

    [Theory]
    [InlineData("foo")]
    [InlineData("read")]
    [InlineData("updates")]
    public void Anything_else_is_rejected(string status) => Assert.Null(NotificationMapping.ParseInboxUnreadOnly(status));

    [Fact]
    public void Rejected_status_is_a_validation_error_with_its_code()
    {
        var error = new InvalidInboxStatusException("foo");
        Assert.Equal("VALIDATION_FAILED", error.Code);
        Assert.Equal(400, error.StatusCode);
        Assert.Equal("InvalidInboxStatus", error.MessageKey);
    }

    [Fact]
    public void Rejected_status_echoes_only_its_first_characters()
    {
        var error = new InvalidInboxStatusException(new string('x', 5000));

        var echoed = Assert.IsType<string>(Assert.Single(error.MessageArgs));
        Assert.Equal(InvalidInboxStatusException.MaxEchoedLength + 1, echoed.Length);
        Assert.StartsWith(new string('x', InvalidInboxStatusException.MaxEchoedLength), echoed);
        Assert.DoesNotContain(new string('x', InvalidInboxStatusException.MaxEchoedLength + 1), error.Message);
    }

    [Fact]
    public void Short_rejected_status_is_echoed_whole()
    {
        var error = new InvalidInboxStatusException("foo");

        Assert.Equal("foo", Assert.Single(error.MessageArgs));
    }
}

public class GetInboxHandlerTests
{
    private static readonly DateTime Start = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private readonly AdminSendsTests.FakeRepository _repository = new();
    private readonly Guid _user = Guid.NewGuid();

    private GetInboxHandler Handler(NotificationConfiguration? configuration = null) =>
        new(_repository, Options.Create(configuration ?? new NotificationConfiguration()),
            new FakeTimeProvider(new DateTimeOffset(Start)));

    /// <summary>Rows come newest first, one minute apart.</summary>
    private void Seed(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _repository.InboxRows.Add(new NotificationView(Guid.NewGuid(), NotificationType.Admin,
                NotificationAudience.User, $"Title {i}", $"Text {i}", null, Start.AddMinutes(-i), false));
        }
    }

    [Fact]
    public async Task Default_limit_is_applied_and_one_extra_row_is_asked_for()
    {
        Seed(30);

        var page = await Handler().HandleAsync(new GetInbox(_user, false, null, null), default);

        Assert.Equal(20, page.Items.Count);
        Assert.Equal(21, _repository.LastInboxQuery!.Value.Take);
        Assert.Equal(_user, _repository.LastInboxQuery!.Value.UserId);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(500, 50)]
    public async Task Limit_is_clamped(int requested, int expected)
    {
        Seed(80);

        var page = await Handler().HandleAsync(new GetInbox(_user, false, null, requested), default);

        Assert.Equal(expected, page.Items.Count);
        Assert.Equal(expected + 1, _repository.LastInboxQuery!.Value.Take);
    }

    [Fact]
    public async Task Next_cursor_points_at_the_last_item_of_the_page_when_there_is_more()
    {
        Seed(3);

        var page = await Handler().HandleAsync(new GetInbox(_user, false, null, 2), default);

        Assert.Equal(2, page.Items.Count);
        Assert.NotNull(page.NextCursor);
        var next = Cursor.Decode(page.NextCursor);
        Assert.Equal(Start.AddMinutes(-1), next!.CreatedAt);
        Assert.Equal(page.Items[^1].Id, next.Id);
    }

    [Fact]
    public async Task Inbox_asks_for_the_same_list_as_the_bell_all_tab()
    {
        await Handler().HandleAsync(new GetInbox(_user, true, null, null), default);

        Assert.Equal(NotificationFilter.All, _repository.LastInboxQuery!.Value.Filter);
    }

    [Fact]
    public async Task Updates_announcements_and_messages_all_appear_in_the_inbox()
    {
        _repository.InboxRows.Add(new NotificationView(Guid.NewGuid(), NotificationType.Update,
            NotificationAudience.Public, "Update", "Text", null, Start, false));
        _repository.InboxRows.Add(new NotificationView(Guid.NewGuid(), NotificationType.Admin,
            NotificationAudience.Public, "Announcement", "Text", null, Start.AddMinutes(-1), true));
        _repository.InboxRows.Add(new NotificationView(Guid.NewGuid(), NotificationType.Admin,
            NotificationAudience.User, "Message", "Text", null, Start.AddMinutes(-2), false));

        var page = await Handler().HandleAsync(new GetInbox(_user, false, null, null), default);

        Assert.Equal(["update:public", "admin:public", "admin:user"], page.Items.Select(i => $"{i.Type}:{i.Audience}"));
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(5, 2)]
    public async Task There_is_no_next_cursor_on_the_last_page(int limit, int rows)
    {
        Seed(rows);

        var page = await Handler().HandleAsync(new GetInbox(_user, false, null, limit), default);

        Assert.Equal(rows, page.Items.Count);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Empty_inbox_is_an_empty_page_without_a_cursor()
    {
        var page = await Handler().HandleAsync(new GetInbox(_user, true, null, null), default);

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unread_only_is_passed_to_the_repository(bool unreadOnly)
    {
        await Handler().HandleAsync(new GetInbox(_user, unreadOnly, null, null), default);

        Assert.Equal(unreadOnly, _repository.LastInboxQuery!.Value.UnreadOnly);
    }

    [Fact]
    public async Task Cursor_is_decoded_and_a_bad_one_is_rejected()
    {
        var before = Start.AddMinutes(-7);

        await Handler().HandleAsync(new GetInbox(_user, false, Cursor.Encode(before), null), default);
        Assert.Equal(before, _repository.LastInboxQuery!.Value.Before!.CreatedAt);
        Assert.Null(_repository.LastInboxQuery!.Value.Before!.Id);

        var id = Guid.NewGuid();
        await Handler().HandleAsync(new GetInbox(_user, false, Cursor.Encode(before, id), null), default);
        Assert.Equal(new NotificationCursor(before, id), _repository.LastInboxQuery!.Value.Before);

        await Assert.ThrowsAsync<InvalidCursorException>(() =>
            Handler().HandleAsync(new GetInbox(_user, false, "%%%", null), default));
    }

    [Fact]
    public async Task Items_are_mapped_without_the_author()
    {
        Seed(1);

        var page = await Handler().HandleAsync(new GetInbox(_user, false, null, null), default);

        var item = Assert.Single(page.Items);
        Assert.Equal("admin", item.Type);
        Assert.Equal("user", item.Audience);
        Assert.Equal("Title 0", item.Title);
        Assert.False(item.Read);
    }
}
