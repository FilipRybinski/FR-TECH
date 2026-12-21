using PhotoDrop.Core.Enums;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Contract values of <c>rules.guestNameMode</c> (HANDOFF): none | optional | required.</summary>
public class GuestNameModeValuesTests
{
    [Theory]
    [InlineData("none", GuestNameMode.Hidden)]
    [InlineData("optional", GuestNameMode.Optional)]
    [InlineData("required", GuestNameMode.Required)]
    public void Contract_value_round_trips(string value, GuestNameMode mode)
    {
        Assert.True(EnumValues.TryParseGuestNameMode(value, out var parsed));
        Assert.Equal(mode, parsed);
        Assert.Equal(value, mode.ToValue());
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("None")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_values_are_refused(string? value) =>
        Assert.False(EnumValues.TryParseGuestNameMode(value, out _));
}
