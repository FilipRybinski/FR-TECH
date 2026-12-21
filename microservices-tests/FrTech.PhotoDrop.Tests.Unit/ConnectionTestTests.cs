using PhotoDrop.Application.Services;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>The obligatory connection test (§ 4.7) in each failure state.</summary>
public class ConnectionTestTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<(TestStart Start, PendingConnection Connection)> StartAsync(TestEnvironment env, string scopes = "drive.file")
    {
        var connection = env.Connection(tested: false);
        var start = await env.Tester.StartAsync(TestEnvironment.Owner, TestTarget.Pending, connection.Id, connection, scopes,
            connection.FolderId, connection.FolderName ?? "Wesele", ConnectionTester.DefaultTestSize, connection.FolderResolved, None);
        return (start, connection);
    }

    private static async Task<ConnectionTestResult> RunAsync(TestEnvironment env, bool browserOk = true)
    {
        var (start, connection) = await StartAsync(env);
        Assert.NotNull(start.State);
        return await env.Tester.CompleteAsync(start.State, connection, browserOk, 120, None);
    }

    private static ConnectionTestStep Step(IEnumerable<ConnectionTestStep> steps, string key) => steps.Single(s => s.Key == key);

    [Fact]
    public async Task All_seven_steps_pass_on_a_healthy_cloud()
    {
        var env = new TestEnvironment();

        var result = await RunAsync(env);

        Assert.True(result.Ok);
        Assert.Equal(TestSteps.All, result.Steps.Select(s => s.Key));
        Assert.All(result.Steps, s => Assert.Equal(TestStepStatus.Ok, s.Status));
        // Both test files (server and "guest") are cleaned up.
        Assert.Equal(["server-file-1", "file-1"], env.Storage.Deleted);
    }

    [Fact]
    public async Task Wider_scope_than_requested_fails_auth_with_SCOPE_MISMATCH()
    {
        var env = new TestEnvironment();

        var (start, _) = await StartAsync(env, scopes: "drive.file drive");

        Assert.Null(start.State);
        Assert.Equal("SCOPE_MISMATCH", Step(start.Steps, TestSteps.Auth).Code);
        Assert.Equal(0, env.Storage.Refreshes);
    }

    [Fact]
    public async Task Dead_token_fails_auth_with_TOKEN_INVALID_and_skips_the_rest()
    {
        var env = new TestEnvironment();
        env.Storage.RefreshFails = true;

        var (start, _) = await StartAsync(env);

        Assert.NotNull(start.Result);
        Assert.False(start.Result.Ok);
        Assert.Equal("TOKEN_INVALID", Step(start.Result.Steps, TestSteps.Auth).Code);
        Assert.All(start.Result.Steps.Skip(1), s => Assert.Equal(TestStepStatus.Skipped, s.Status));
    }

    [Theory]
    [InlineData(StorageErrorKind.Failed, "FOLDER_FAILED")]
    [InlineData(StorageErrorKind.NotFound, "FOLDER_FAILED")]
    [InlineData(StorageErrorKind.AdminPolicy, "ADMIN_POLICY")]
    public async Task Folder_errors(StorageErrorKind kind, string code)
    {
        var env = new TestEnvironment();
        env.Storage.FolderFails = kind;

        var (start, _) = await StartAsync(env);

        Assert.Equal(code, Step(start.Steps, TestSteps.Folder).Code);
        Assert.False(start.Result!.Ok);
    }

    [Theory]
    [InlineData(StorageErrorKind.StorageFull, "STORAGE_FULL")]
    [InlineData(StorageErrorKind.Failed, "WRITE_FAILED")]
    public async Task Server_write_errors(StorageErrorKind kind, string code)
    {
        var env = new TestEnvironment();
        env.Storage.WriteFails = kind;

        var (start, _) = await StartAsync(env);

        Assert.Equal(code, Step(start.Steps, TestSteps.ServerWrite).Code);
        Assert.False(start.Result!.Ok);
    }

    [Fact]
    public async Task Upload_session_refused_fails_the_browser_step_and_cleans_the_server_file()
    {
        var env = new TestEnvironment();
        env.Storage.BeginFails = StorageErrorKind.Failed;

        var (start, _) = await StartAsync(env);

        Assert.Equal("WRITE_FAILED", Step(start.Steps, TestSteps.BrowserUpload).Code);
        Assert.Equal(["server-file-1"], env.Storage.Deleted);
    }

    [Fact]
    public async Task Browser_that_could_not_upload_gives_BROWSER_BLOCKED()
    {
        var env = new TestEnvironment();

        var result = await RunAsync(env, browserOk: false);

        Assert.False(result.Ok);
        Assert.Equal("BROWSER_BLOCKED", Step(result.Steps, TestSteps.BrowserUpload).Code);
        Assert.Equal(TestStepStatus.Skipped, Step(result.Steps, TestSteps.Verify).Status);
    }

    [Fact]
    public async Task File_with_another_size_gives_VERIFY_FAILED()
    {
        var env = new TestEnvironment();
        env.Storage.Find = spec => new StoredFile("file-1", spec.Size - 1, spec.MimeType, spec.FolderId, null);

        var result = await RunAsync(env);

        Assert.False(result.Ok);
        Assert.Equal("VERIFY_FAILED", Step(result.Steps, TestSteps.Verify).Code);
    }

    [Fact]
    public async Task File_in_another_folder_gives_VERIFY_FAILED()
    {
        var env = new TestEnvironment();
        env.Storage.Find = spec => new StoredFile("file-1", spec.Size, spec.MimeType, "somewhere-else", null);

        var result = await RunAsync(env);

        Assert.Equal("VERIFY_FAILED", Step(result.Steps, TestSteps.Verify).Code);
    }

    [Fact]
    public async Task Missing_file_gives_VERIFY_FAILED()
    {
        var env = new TestEnvironment();
        env.Storage.Find = _ => null;

        var result = await RunAsync(env);

        Assert.Equal("VERIFY_FAILED", Step(result.Steps, TestSteps.Verify).Code);
    }

    [Fact]
    public async Task Cleanup_failure_is_only_a_warning()
    {
        var env = new TestEnvironment();
        env.Storage.DeleteFails = true;

        var result = await RunAsync(env);

        Assert.True(result.Ok);
        Assert.Equal(TestStepStatus.Warn, Step(result.Steps, TestSteps.Cleanup).Status);
        Assert.Equal("CLEANUP_FAILED", Step(result.Steps, TestSteps.Cleanup).Code);
    }

    [Fact]
    public async Task Less_than_1_GB_free_is_a_LOW_SPACE_warning_with_the_photo_count()
    {
        var env = new TestEnvironment();
        env.Storage.Quota = new StorageQuota(15L * 1024 * 1024 * 1024 - 400L * 1024 * 1024, 15L * 1024 * 1024 * 1024);

        var result = await RunAsync(env);

        Assert.True(result.Ok);
        var quota = Step(result.Steps, TestSteps.Quota);
        Assert.Equal("LOW_SPACE", quota.Code);
        Assert.Equal(100, quota.Value);
    }

    [Fact]
    public async Task Unknown_quota_is_a_warning()
    {
        var env = new TestEnvironment();
        env.Storage.QuotaFails = StorageErrorKind.Failed;

        var result = await RunAsync(env);

        Assert.True(result.Ok);
        Assert.Equal("QUOTA_UNKNOWN", Step(result.Steps, TestSteps.Quota).Code);
    }

    [Fact]
    public async Task Test_state_belongs_to_its_owner_and_target()
    {
        var env = new TestEnvironment();
        var (start, connection) = await StartAsync(env);

        await Assert.ThrowsAsync<global::PhotoDrop.Core.Exceptions.TestNotFoundException>(() =>
            env.Tester.GetStateAsync(Guid.NewGuid(), start.TestId, TestTarget.Pending, connection.Id, None));
        await Assert.ThrowsAsync<global::PhotoDrop.Core.Exceptions.TestNotFoundException>(() =>
            env.Tester.GetStateAsync(TestEnvironment.Owner, start.TestId, TestTarget.Event, connection.Id, None));
        Assert.Equal(start.TestId, (await env.Tester.GetStateAsync(TestEnvironment.Owner, start.TestId, TestTarget.Pending, connection.Id, None)).TestId);
    }

    [Fact]
    public async Task Choosing_another_folder_resets_the_passed_test()
    {
        var env = new TestEnvironment();
        var connection = env.Connection();
        Assert.True(connection.LastTestOk);

        connection.ChooseFolder(null, "Inny", null);

        Assert.False(connection.LastTestOk);
        Assert.Null(connection.LastTest);
    }
}
