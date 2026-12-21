using Shared.Core.Configuration;
using Shared.Infrastructure.Authorization;

namespace FrTech.Shared.Tests.Unit;

public class SigningKeyValidationTests
{
    private static readonly string ExternalKey = new('e', Extensions.MinimumSigningKeyBytes);
    private static readonly string InternalKey = new('i', Extensions.MinimumSigningKeyBytes);

    [Fact]
    public void Accepts_two_different_keys_of_the_minimum_length()
    {
        Extensions.EnsureSigningKeys(Settings(ExternalKey), Settings(InternalKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short-key")]
    public void Rejects_a_missing_or_short_external_key(string key)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => Extensions.EnsureSigningKeys(Settings(key), Settings(InternalKey)));

        Assert.Contains(nameof(ExternalAuthorizationConfiguration), error.Message);
    }

    [Fact]
    public void Rejects_a_short_internal_key()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => Extensions.EnsureSigningKeys(Settings(ExternalKey), Settings(InternalKey[..^1])));

        Assert.Contains(nameof(InternalAuthorizationConfiguration), error.Message);
    }

    [Fact]
    public void Rejects_the_same_key_for_session_and_internal_tokens()
    {
        Assert.Throws<InvalidOperationException>(
            () => Extensions.EnsureSigningKeys(Settings(ExternalKey), Settings(ExternalKey)));
    }

    private static AuthorizationConfiguration Settings(string key) =>
        new InternalAuthorizationConfiguration { SigningKey = key };
}
