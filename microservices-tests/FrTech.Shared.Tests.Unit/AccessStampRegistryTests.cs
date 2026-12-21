using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shared.Core.Access;
using Shared.Core.Configuration;
using Shared.Infrastructure.Access;

namespace FrTech.Shared.Tests.Unit;

public class AccessStampRegistryTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly AccessStampRegistry _registry;

    public AccessStampRegistryTests()
    {
        _registry = new AccessStampRegistry(
            Options.Create(new ExternalAuthorizationConfiguration { Expiry = TimeSpan.FromHours(1) }), _time);
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    [Fact]
    public void Tokens_of_users_without_a_recent_change_are_current()
    {
        Assert.True(_registry.IsCurrent(Guid.NewGuid(), null));
    }

    [Fact]
    public void After_a_change_only_the_new_stamp_is_current()
    {
        var user = Guid.NewGuid();
        var stamp = Guid.NewGuid();
        _registry.Apply(new UserAccessChanged(user, stamp, Now));

        Assert.True(_registry.IsCurrent(user, stamp.ToString()));
        Assert.False(_registry.IsCurrent(user, Guid.NewGuid().ToString()));
        Assert.False(_registry.IsCurrent(user, null));
    }

    [Fact]
    public void An_older_change_arriving_late_does_not_win()
    {
        var user = Guid.NewGuid();
        var newer = Guid.NewGuid();
        _registry.Apply(new UserAccessChanged(user, newer, Now));
        _registry.Apply(new UserAccessChanged(user, Guid.NewGuid(), Now.AddMinutes(-1)));

        Assert.True(_registry.IsCurrent(user, newer.ToString()));
    }

    [Fact]
    public void A_change_older_than_the_token_lifetime_is_forgotten()
    {
        var user = Guid.NewGuid();
        _registry.Apply(new UserAccessChanged(user, Guid.NewGuid(), Now));
        _time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        _registry.Apply(new UserAccessChanged(Guid.NewGuid(), Guid.NewGuid(), Now));   // pruning runs on Apply

        Assert.True(_registry.IsCurrent(user, null));
    }
}

public class UtcDateTimeConverterTests
{
    [Fact]
    public void Stored_times_without_a_kind_are_written_as_utc()
    {
        var options = new System.Text.Json.JsonSerializerOptions { Converters = { new global::Shared.Infrastructure.Serialization.UtcDateTimeConverter() } };
        var json = System.Text.Json.JsonSerializer.Serialize(new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Unspecified), options);
        Assert.Equal("\"2026-12-06T15:00:00Z\"", json);
    }
}
