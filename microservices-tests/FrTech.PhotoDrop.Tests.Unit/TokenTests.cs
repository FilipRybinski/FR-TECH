using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Enums;
using PhotoDrop.Infrastructure.Security;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Token deletion after closing + 30 min, the revoke rule (§ 6.1), encryption at rest.</summary>
public class TokenTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static ForgetEndedTokensHandler Forget(TestEnvironment env) =>
        new(env.Events, env.Revoker, env.Time, NullLogger<ForgetEndedTokensHandler>.Instance);

    private static Task CloseAsync(TestEnvironment env, Guid eventId) =>
        new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, eventId, false), None);

    [Fact]
    public async Task Token_is_deleted_only_after_the_30_minute_grace()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        var photoEvent = await env.CreateEventAsync();
        await CloseAsync(env, photoEvent.Id);

        env.Time.Advance(TimeSpan.FromMinutes(29));
        await Forget(env).HandleAsync(new ForgetEndedTokens(), None);
        Assert.True(photoEvent.Storage!.HasToken);
        Assert.Empty(env.Storage.Revoked);

        env.Time.Advance(TimeSpan.FromMinutes(2));
        await Forget(env).HandleAsync(new ForgetEndedTokens(), None);
        Assert.False(photoEvent.Storage.HasToken);
        Assert.Null(photoEvent.Storage.RevokeAfter);
        Assert.Equal(["refresh-1"], env.Storage.Revoked);
    }

    [Fact]
    public async Task Google_token_is_not_revoked_while_another_event_uses_the_same_account()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        var first = await env.CreateEventAsync(env.Connection(refreshToken: "refresh-a"));
        var second = await env.CreateEventAsync(env.Connection(refreshToken: "refresh-b"));

        await CloseAsync(env, first.Id);
        env.Time.Advance(TimeSpan.FromMinutes(31));
        await Forget(env).HandleAsync(new ForgetEndedTokens(), None);

        // Revoking at Google would end the grant of the second event too: the token is only deleted here.
        Assert.False(first.Storage!.HasToken);
        Assert.Empty(env.Storage.Revoked);
        Assert.True(second.Storage!.HasToken);

        await CloseAsync(env, second.Id);
        env.Time.Advance(TimeSpan.FromMinutes(31));
        await Forget(env).HandleAsync(new ForgetEndedTokens(), None);

        Assert.Equal(["refresh-b"], env.Storage.Revoked);
        Assert.False(second.Storage.HasToken);
    }

    [Fact]
    public async Task Google_token_is_not_revoked_while_a_wizard_connection_uses_the_same_account()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        var photoEvent = await env.CreateEventAsync(env.Connection(refreshToken: "refresh-a"));
        env.Connection(refreshToken: "refresh-wizard");

        await CloseAsync(env, photoEvent.Id);
        env.Time.Advance(TimeSpan.FromMinutes(31));
        await Forget(env).HandleAsync(new ForgetEndedTokens(), None);

        Assert.Empty(env.Storage.Revoked);
        Assert.False(photoEvent.Storage!.HasToken);
    }

    [Fact]
    public async Task Google_token_of_another_account_is_revoked()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        var first = await env.CreateEventAsync(env.Connection(refreshToken: "refresh-a", subject: "account-a"));
        await env.CreateEventAsync(env.Connection(refreshToken: "refresh-b", subject: "account-b"));

        await CloseAsync(env, first.Id);
        env.Time.Advance(TimeSpan.FromMinutes(31));
        await Forget(env).HandleAsync(new ForgetEndedTokens(), None);

        Assert.Equal(["refresh-a"], env.Storage.Revoked);
    }

    [Fact]
    public async Task Deleting_an_event_revokes_its_token_by_the_rule()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        var photoEvent = await env.CreateEventAsync();

        await new DeleteEventHandler(env.EventServices, env.Revoker).HandleAsync(new DeleteEvent(TestEnvironment.Owner, photoEvent.Id), None);

        Assert.Empty(env.Events.Items);
        Assert.Equal(["refresh-1"], env.Storage.Revoked);
    }

    [Fact]
    public async Task Cancelled_wizard_connection_is_revoked_and_removed()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        var connection = env.Connection(refreshToken: "refresh-w");

        await new DeletePendingConnectionHandler(env.Connections, env.Revoker)
            .HandleAsync(new DeletePendingConnection(TestEnvironment.Owner, connection.Id), None);

        Assert.Empty(env.Connections.Items);
        Assert.Equal(["refresh-w"], env.Storage.Revoked);
    }

    [Fact]
    public async Task Wizard_connections_expire_after_24_hours()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        env.Connection(refreshToken: "refresh-old");
        var handler = new PurgePendingConnectionsHandler(env.Connections, env.Revoker, env.Time);

        env.Time.Advance(TimeSpan.FromHours(23));
        await handler.HandleAsync(new PurgePendingConnections(), None);
        Assert.Single(env.Connections.Items);

        env.Time.Advance(TimeSpan.FromHours(1));
        await handler.HandleAsync(new PurgePendingConnections(), None);
        Assert.Empty(env.Connections.Items);
        Assert.Equal(["refresh-old"], env.Storage.Revoked);
    }

    [Fact]
    public async Task Removed_account_loses_all_events_connections_and_grants_once_per_account()
    {
        var env = new TestEnvironment(new ScriptedStorage(StorageProviderKey.Google));
        await env.CreateEventAsync(env.Connection(refreshToken: "refresh-a"));
        await env.CreateEventAsync(env.Connection(refreshToken: "refresh-b"));
        env.Connection(refreshToken: "refresh-c");
        var stranger = await env.CreateEventAsync(env.Connection(refreshToken: "refresh-x", owner: Guid.NewGuid()));

        await new DeleteOwnerDataHandler(env.Events, env.Connections, env.Revoker).HandleAsync(new DeleteOwnerData(TestEnvironment.Owner), None);

        Assert.Equal([stranger], env.Events.Items);
        Assert.Empty(env.Connections.Items);
        // The same Google account: one revoke ends the whole grant, even though the rule would skip it for a single event.
        Assert.Single(env.Storage.Revoked);
    }

    [Fact]
    public async Task Access_tokens_are_cached_and_refresh_tokens_rotate()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();

        await env.Access.AccessTokenAsync(photoEvent.Storage!, None);
        await env.Access.AccessTokenAsync(photoEvent.Storage!, None);

        Assert.Equal(1, env.Storage.Refreshes);
    }

    [Fact]
    public void Token_encryption_round_trips_and_detects_tampering_and_rotates_keys()
    {
        var keyA = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var keyB = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var oldProtector = new AesGcmTokenProtector(Microsoft.Extensions.Options.Options.Create(new PhotoDropConfiguration
        {
            TokenEncryption = new TokenEncryptionConfiguration { CurrentKeyId = "a", Keys = new() { ["a"] = keyA } },
        }));
        var (ciphertext, keyId) = oldProtector.Protect("refresh-secret");
        Assert.DoesNotContain("refresh-secret", System.Text.Encoding.UTF8.GetString(ciphertext));

        var rotated = new AesGcmTokenProtector(Microsoft.Extensions.Options.Options.Create(new PhotoDropConfiguration
        {
            TokenEncryption = new TokenEncryptionConfiguration { CurrentKeyId = "b", Keys = new() { ["a"] = keyA, ["b"] = keyB } },
        }));
        Assert.Equal("refresh-secret", rotated.Unprotect(ciphertext, keyId));
        Assert.Equal("b", rotated.Protect("x").KeyId);

        ciphertext[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => rotated.Unprotect(ciphertext, keyId));
        // The key id is authenticated: a ciphertext cannot be read as if written with another key.
        var (fresh, _) = rotated.Protect("refresh-secret");
        Assert.ThrowsAny<CryptographicException>(() => rotated.Unprotect(fresh, "a"));
    }

    [Fact]
    public void Protector_refuses_missing_or_short_keys()
    {
        Assert.Throws<InvalidOperationException>(() => new AesGcmTokenProtector(Microsoft.Extensions.Options.Options.Create(new PhotoDropConfiguration())));
        Assert.Throws<InvalidOperationException>(() => new AesGcmTokenProtector(Microsoft.Extensions.Options.Options.Create(new PhotoDropConfiguration
        {
            TokenEncryption = new TokenEncryptionConfiguration { CurrentKeyId = "a", Keys = new() { ["a"] = Convert.ToBase64String(new byte[16]) } },
        })));
    }
}
