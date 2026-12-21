using PhotoDrop.Infrastructure.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

public class DriveQueryTests
{
    [Theory]
    [InlineData("abc123", "abc123")]
    [InlineData("x' or name contains '", "x\\' or name contains \\'")]
    [InlineData("a\\b", "a\\\\b")]
    public void Values_cannot_end_the_quoted_string(string value, string expected) =>
        Assert.Equal(expected, GoogleDriveProvider.QueryValue(value));
}
