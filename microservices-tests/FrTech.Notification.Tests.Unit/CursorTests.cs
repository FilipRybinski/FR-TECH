using Notification.Application.Mapping;
using Notification.Core.DTO;
using Notification.Core.Exceptions;

namespace FrTech.Notification.Tests.Unit;

public class CursorTests
{
    [Fact]
    public void Round_trip()
    {
        var createdAt = new DateTime(2026, 12, 5, 10, 40, 12, 345, DateTimeKind.Utc).AddTicks(6780);
        Assert.Equal(new NotificationCursor(createdAt), Cursor.Decode(Cursor.Encode(createdAt)));
    }

    [Fact]
    public void Round_trip_keeps_the_id_that_breaks_ties()
    {
        var createdAt = new DateTime(2026, 12, 5, 10, 40, 12, 345, DateTimeKind.Utc).AddTicks(6780);
        var id = Guid.NewGuid();

        Assert.Equal(new NotificationCursor(createdAt, id), Cursor.Decode(Cursor.Encode(createdAt, id)));
    }

    [Fact]
    public void Same_time_gives_different_cursors_for_different_ids()
    {
        var createdAt = new DateTime(2026, 12, 5, 10, 40, 12, DateTimeKind.Utc);

        Assert.NotEqual(Cursor.Encode(createdAt, Guid.NewGuid()), Cursor.Encode(createdAt, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Empty_cursor_means_first_page(string? cursor) => Assert.Null(Cursor.Decode(cursor));

    [Theory]
    [InlineData("%%%")]
    [InlineData("YWJj")] // "abc"
    [InlineData("LTE")] // "-1"
    [InlineData("MTIzNC0")] // "1234-" (empty id)
    [InlineData("MTIzNC1ub3QtYS1ndWlk")] // "1234-not-a-guid"
    [InlineData("LTAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAw")] // starts with a dash
    public void Garbage_is_rejected(string cursor) => Assert.Throws<InvalidCursorException>(() => Cursor.Decode(cursor));
}
