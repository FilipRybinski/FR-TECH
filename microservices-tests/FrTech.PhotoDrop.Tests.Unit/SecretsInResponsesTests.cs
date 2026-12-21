using System.Reflection;
using System.Text.Json;
using PhotoDrop.Application.Services;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Refresh tokens, access tokens and session URLs never leave the server in organizer responses.</summary>
public class SecretsInResponsesTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void No_dto_has_a_token_or_secret_property()
    {
        var forbidden = new[] { "RefreshToken", "AccessToken", "Encrypted", "Secret", "KeyId", "ProviderState", "PinHash" };
        var properties = typeof(PhotoEventDto).Assembly.GetTypes()
            .Where(t => t.Namespace == "PhotoDrop.Core.DTO")
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => $"{t.Name}.{p.Name}"))
            .ToList();

        Assert.NotEmpty(properties);
        Assert.DoesNotContain(properties, p => forbidden.Any(f => p.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Organizer_responses_carry_no_token_or_session_url()
    {
        var env = new TestEnvironment();
        var connection = env.Connection(tested: false, refreshToken: "refresh-super-secret");
        var subjects = new TestSubjects(env.Pending, env.Connections, env.Events);
        var start = await new StartConnectionTestHandler(subjects, env.Tester, env.RateLimiter, env.Options)
            .HandleAsync(new StartConnectionTest(TestEnvironment.Owner, TestTarget.Pending, connection.Id, null), None);
        var result = await new CompleteConnectionTestHandler(subjects, env.Tester)
            .HandleAsync(new CompleteConnectionTest(TestEnvironment.Owner, TestTarget.Pending, connection.Id, start.TestId, true, 100), None);
        Assert.True(result.Ok);
        var pending = await new GetPendingConnectionHandler(env.Pending).HandleAsync(new GetPendingConnection(TestEnvironment.Owner, connection.Id), None);
        var photoEvent = await env.CreateEventAsync(connection);
        var eventDto = await new GetEventHandler(env.EventServices).HandleAsync(new GetEvent(TestEnvironment.Owner, photoEvent.Id), None);
        var list = await new ListEventsHandler(env.EventServices).HandleAsync(new ListEvents(TestEnvironment.Owner, null, null, null, null), None);

        var json = string.Join("\n", new object[] { result, pending, eventDto, list }.Select(o => JsonSerializer.Serialize(o, Json)));

        Assert.DoesNotContain("refresh-super-secret", json);
        Assert.DoesNotContain(env.Storage.AccessToken, json);
        Assert.DoesNotContain(env.Storage.SessionUrl, json);
        Assert.DoesNotContain("pbkdf2", json);
    }

    [Fact]
    public async Task Test_start_gives_the_browser_its_upload_url_but_keeps_the_provider_state_encrypted()
    {
        var env = new TestEnvironment();
        var connection = env.Connection(tested: false);
        var start = await env.Tester.StartAsync(TestEnvironment.Owner, TestTarget.Pending, connection.Id, connection, "drive.file",
            connection.FolderId, "Wesele", ConnectionTester.DefaultTestSize, connection.FolderResolved, None);

        Assert.NotNull(start.State);
        Assert.NotNull(start.State.ProtectedProviderState);
        Assert.DoesNotContain(env.Storage.SessionUrl, start.State.ProtectedProviderState);
        Assert.Equal(env.Storage.SessionUrl, env.Tester.ProviderState(start.State));
        var cached = await env.Cache.GetAsync(CacheKeys.Test(start.TestId), None);
        Assert.NotNull(cached);
        Assert.DoesNotContain(env.Storage.SessionUrl, cached);
        Assert.DoesNotContain(env.Storage.AccessToken, cached);
    }

    [Fact]
    public async Task Access_token_cache_entry_is_encrypted()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();

        await env.Access.AccessTokenAsync(photoEvent.Storage!, None);

        var cached = await env.Cache.GetAsync(CacheKeys.AccessToken(photoEvent.Storage!.CredentialsKey), None);
        Assert.NotNull(cached);
        Assert.DoesNotContain(env.Storage.AccessToken, cached);
    }

    [Fact]
    public void Storage_errors_do_not_echo_tokens()
    {
        var exception = new StorageException(StorageErrorKind.TokenInvalid, "Google Drive returned 401 (TokenInvalid)");
        Assert.DoesNotContain("token=", exception.Message);
    }
}
