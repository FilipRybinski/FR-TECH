using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Application.Services;

/// <summary>What a test checks: a wizard connection or the storage of an event.</summary>
public enum TestTarget
{
    Pending,
    Event,
}

/// <summary>State of a started test between the two requests (cache, 15 min). Holds no secret except the protected provider state.</summary>
public sealed record TestState(
    Guid TestId,
    Guid OwnerUserId,
    TestTarget Target,
    Guid TargetId,
    string FolderId,
    string? ServerFileId,
    long Size,
    string Mode,
    string? ProtectedProviderState,
    List<ConnectionTestStep> Steps);

/// <summary>Steps 1–3 done; <see cref="State"/> null when they failed (then <see cref="Result"/> is final).</summary>
public sealed record TestStart(Guid TestId, IReadOnlyList<ConnectionTestStep> Steps, TestState? State, UploadTarget? Upload,
    ConnectionTestResult? Result);

/// <summary>
/// The connection test of § 4.7. It goes the same way as a guest's photo: the server does steps 1–3 and 5–7, the browser
/// step 4 (upload of a test image). Test files are deleted afterwards whatever happened. Failures become step codes
/// (<c>TOKEN_INVALID</c>, <c>SCOPE_MISMATCH</c>, <c>FOLDER_FAILED</c>, <c>ADMIN_POLICY</c>, <c>STORAGE_FULL</c>,
/// <c>WRITE_FAILED</c>, <c>BROWSER_BLOCKED</c>, <c>VERIFY_FAILED</c>, <c>CLEANUP_FAILED</c>, <c>LOW_SPACE</c>).
/// </summary>
public sealed class ConnectionTester(
    StorageAccess access,
    IPhotoDropCache cache,
    IOptions<PhotoDropConfiguration> options,
    TimeProvider timeProvider,
    ILogger<ConnectionTester> logger)
{
    public const long DefaultTestSize = 40 * 1024;
    public const long MaxTestSize = 2 * 1024 * 1024;
    public const string ServerFileName = "_test-fr-tech.txt";
    public const string BrowserFileName = "_test-fr-tech.png";
    public const long LowSpaceBytes = 1024L * 1024 * 1024;
    public const long BytesPerPhoto = 4L * 1024 * 1024;
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(15);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Steps 1–3 and the start of step 4. <paramref name="folderResolved"/> receives the created/found folder.</summary>
    public async Task<TestStart> StartAsync(Guid ownerUserId, TestTarget target, Guid targetId, ICloudCredentials credentials,
        string scopes, string? folderId, string folderName, long size, Action<StorageFolder> folderResolved,
        CancellationToken cancellationToken)
    {
        var testId = Guid.NewGuid();
        var first = await FirstStepsAsync(credentials, scopes, folderId, folderName, folderResolved, cancellationToken);
        var steps = first.Steps;
        if (first.Token is not { } token || first.Folder is not { } folder || first.ServerFileId is not { } serverFileId)
        {
            return Finished(testId, steps);
        }

        // 4. browserUpload: the browser sends a test image the way a guest would.
        var provider = access.Provider(credentials.Provider);
        UploadTarget upload;
        try
        {
            upload = await provider.BeginUploadAsync(token, Spec(testId, folder.Id, size), cancellationToken);
        }
        catch (StorageException exception)
        {
            logger.LogWarning("Test {TestId}: starting the browser upload failed ({Kind})", testId, exception.Kind);
            steps.Add(new ConnectionTestStep(TestSteps.BrowserUpload, TestStepStatus.Fail,
                exception.Kind == StorageErrorKind.StorageFull ? "STORAGE_FULL" : "WRITE_FAILED", null, 0));
            await TryDeleteAsync(provider, token, serverFileId, cancellationToken);
            return Finished(testId, steps);
        }

        var state = new TestState(testId, ownerUserId, target, targetId, folder.Id, serverFileId, size, upload.Mode.ToValue(),
            upload.ProviderState is null ? null : access.Protect(upload.ProviderState), steps);
        await cache.SetAsync(CacheKeys.Test(testId), JsonSerializer.Serialize(state, Json), StateLifetime, cancellationToken);
        return new TestStart(testId, steps, state, upload, null);
    }

    private sealed record FirstSteps(List<ConnectionTestStep> Steps, string? Token, StorageFolder? Folder, string? ServerFileId);

    /// <summary>Steps 1–3; on a failure the later values are null.</summary>
    private async Task<FirstSteps> FirstStepsAsync(ICloudCredentials credentials, string scopes, string? folderId, string folderName,
        Action<StorageFolder> folderResolved, CancellationToken cancellationToken)
    {
        var steps = new List<ConnectionTestStep>();
        var provider = access.Provider(credentials.Provider);

        // 1. auth: a fresh access token and exactly the minimal scope.
        var watch = Stopwatch.StartNew();
        string token;
        try
        {
            if (!provider.ScopesAreMinimal(scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            {
                throw new StorageException(StorageErrorKind.ScopeMismatch, "Granted scopes differ from the minimal ones");
            }

            await access.ForgetAccessTokenAsync(credentials, cancellationToken);
            token = await access.AccessTokenAsync(credentials, cancellationToken);
            steps.Add(Ok(TestSteps.Auth, watch));
        }
        catch (StorageException exception)
        {
            steps.Add(Fail(TestSteps.Auth, exception.Kind == StorageErrorKind.ScopeMismatch ? "SCOPE_MISMATCH" : "TOKEN_INVALID", watch));
            return new FirstSteps(steps, null, null, null);
        }

        // 2. folder: create or find the event folder.
        watch.Restart();
        StorageFolder folder;
        try
        {
            folder = await provider.EnsureEventFolderAsync(token, folderId, folderName, cancellationToken);
            folderResolved(folder);
            steps.Add(Ok(TestSteps.Folder, watch));
        }
        catch (StorageException exception)
        {
            steps.Add(Fail(TestSteps.Folder, exception.Kind switch
            {
                StorageErrorKind.AdminPolicy or StorageErrorKind.AdminConsentRequired => "ADMIN_POLICY",
                StorageErrorKind.TokenInvalid => "TOKEN_INVALID",
                _ => "FOLDER_FAILED",
            }, watch));
            return new FirstSteps(steps, null, null, null);
        }

        // 3. serverWrite: a 1 KB text file written by the server.
        watch.Restart();
        try
        {
            var serverFileId = await provider.WriteFileAsync(token, folder.Id, ServerFileName, "text/plain", TestFileContent(),
                cancellationToken);
            steps.Add(Ok(TestSteps.ServerWrite, watch));
            return new FirstSteps(steps, token, folder, serverFileId);
        }
        catch (StorageException exception)
        {
            steps.Add(Fail(TestSteps.ServerWrite, exception.Kind == StorageErrorKind.StorageFull ? "STORAGE_FULL" : "WRITE_FAILED", watch));
            return new FirstSteps(steps, null, null, null);
        }
    }

    public async Task<TestState> GetStateAsync(Guid ownerUserId, Guid testId, TestTarget target, Guid targetId,
        CancellationToken cancellationToken)
    {
        var raw = await cache.GetAsync(CacheKeys.Test(testId), cancellationToken);
        var state = raw is null ? null : JsonSerializer.Deserialize<TestState>(raw, Json);
        if (state is null || state.OwnerUserId != ownerUserId || state.Target != target || state.TargetId != targetId)
        {
            throw new TestNotFoundException();
        }

        return state;
    }

    public string? ProviderState(TestState state) =>
        state.ProtectedProviderState is { } value && access.TryUnprotect(value, out var secret) ? secret : null;

    /// <summary>Steps 4 (as reported by the browser) to 7; deletes both test files.</summary>
    public async Task<ConnectionTestResult> CompleteAsync(TestState state, ICloudCredentials credentials, bool browserOk,
        long browserDurationMs, CancellationToken cancellationToken)
    {
        await cache.RemoveAsync(CacheKeys.Test(state.TestId), cancellationToken);
        var steps = new List<ConnectionTestStep>(state.Steps)
        {
            new(TestSteps.BrowserUpload, browserOk ? TestStepStatus.Ok : TestStepStatus.Fail, browserOk ? null : "BROWSER_BLOCKED",
                null, Math.Max(0, browserDurationMs)),
        };

        var provider = access.Provider(credentials.Provider);
        var watch = Stopwatch.StartNew();
        string token;
        try
        {
            token = await access.AccessTokenAsync(credentials, cancellationToken);
        }
        catch (StorageException)
        {
            steps.Add(new ConnectionTestStep(TestSteps.Verify, TestStepStatus.Fail, "TOKEN_INVALID", null, 0));
            steps.Add(Skipped(TestSteps.Cleanup));
            steps.Add(Skipped(TestSteps.Quota));
            return Result(steps);
        }

        // 5. verify: the file is where it should be, with the declared size.
        StoredFile? uploaded = null;
        if (browserOk)
        {
            try
            {
                uploaded = await provider.FindUploadAsync(token, Spec(state.TestId, state.FolderId, state.Size), ProviderState(state),
                    cancellationToken);
                var valid = uploaded is not null && uploaded.Size == state.Size
                            && (uploaded.ParentId is null || uploaded.ParentId == state.FolderId);
                steps.Add(valid ? Ok(TestSteps.Verify, watch) : Fail(TestSteps.Verify, "VERIFY_FAILED", watch));
            }
            catch (StorageException)
            {
                steps.Add(Fail(TestSteps.Verify, "VERIFY_FAILED", watch));
            }
        }
        else
        {
            steps.Add(Skipped(TestSteps.Verify));
        }

        // 6. cleanup: a failure here is only a warning.
        watch.Restart();
        var cleaned = await TryDeleteAsync(provider, token, state.ServerFileId, cancellationToken)
                      & await TryDeleteAsync(provider, token, uploaded?.Id, cancellationToken);
        steps.Add(cleaned ? Ok(TestSteps.Cleanup, watch) : Warn(TestSteps.Cleanup, "CLEANUP_FAILED", null, watch));

        // 7. quota
        steps.Add(await QuotaStepAsync(provider, token, cancellationToken));
        return Result(steps);
    }

    /// <summary>Daily health check of an active event (steps 1, 3, 5–7 without the browser): the server checks its own file.</summary>
    public async Task<ConnectionTestResult> RunServerOnlyAsync(ICloudCredentials credentials, string scopes, string folderId,
        string folderName, CancellationToken cancellationToken)
    {
        var first = await FirstStepsAsync(credentials, scopes, folderId, folderName, _ => { }, cancellationToken);
        var steps = first.Steps;
        if (first.Token is not { } token)
        {
            return WithSkipped(steps);
        }

        var provider = access.Provider(credentials.Provider);
        steps.Add(Skipped(TestSteps.BrowserUpload));
        steps.Add(new ConnectionTestStep(TestSteps.Verify, TestStepStatus.Ok, null, null, 0));
        var watch = Stopwatch.StartNew();
        var cleaned = await TryDeleteAsync(provider, token, first.ServerFileId, cancellationToken);
        steps.Add(cleaned ? Ok(TestSteps.Cleanup, watch) : Warn(TestSteps.Cleanup, "CLEANUP_FAILED", null, watch));
        steps.Add(await QuotaStepAsync(provider, token, cancellationToken));
        return Result(steps);
    }

    private async Task<ConnectionTestStep> QuotaStepAsync(IStorageProvider provider, string token, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var quota = await provider.GetQuotaAsync(token, cancellationToken);
            if (quota.FreeBytes is not { } free)
            {
                return new ConnectionTestStep(TestSteps.Quota, TestStepStatus.Ok, null, null, watch.ElapsedMilliseconds);
            }

            return free < LowSpaceBytes
                ? Warn(TestSteps.Quota, "LOW_SPACE", free / BytesPerPhoto, watch)
                : new ConnectionTestStep(TestSteps.Quota, TestStepStatus.Ok, null, free / BytesPerPhoto, watch.ElapsedMilliseconds);
        }
        catch (StorageException)
        {
            return Warn(TestSteps.Quota, "QUOTA_UNKNOWN", null, watch);
        }
    }

    private UploadSpec Spec(Guid testId, string folderId, long size) =>
        new(folderId, BrowserFileName, "image/png", size, $"test-{testId:N}", options.Value.AppOrigin);

    private static byte[] TestFileContent() =>
        Encoding.UTF8.GetBytes("FR-TECH connection test. This file is deleted automatically.\n".PadRight(1024, '.'));

    private async Task<bool> TryDeleteAsync(IStorageProvider provider, string token, string? fileId, CancellationToken cancellationToken)
    {
        if (fileId is null)
        {
            return true;
        }

        try
        {
            await provider.DeleteAsync(token, fileId, cancellationToken);
            return true;
        }
        catch (StorageException exception) when (exception.Kind == StorageErrorKind.NotFound)
        {
            return true;
        }
        catch (StorageException exception)
        {
            logger.LogWarning("Deleting a test file failed ({Kind})", exception.Kind);
            return false;
        }
    }

    private TestStart Finished(Guid testId, List<ConnectionTestStep> steps)
    {
        var result = WithSkipped(steps);
        return new TestStart(testId, result.Steps, null, null, result);
    }

    /// <summary>Marks the steps that did not run as skipped and builds the result.</summary>
    private ConnectionTestResult WithSkipped(List<ConnectionTestStep> steps)
    {
        foreach (var key in TestSteps.All.Where(key => steps.All(s => s.Key != key)))
        {
            steps.Add(Skipped(key));
        }

        return Result(steps);
    }

    private ConnectionTestResult Result(List<ConnectionTestStep> steps) =>
        new(steps.All(s => s.Status != TestStepStatus.Fail), timeProvider.GetUtcNow().UtcDateTime, steps);

    private static ConnectionTestStep Ok(string key, Stopwatch watch) =>
        new(key, TestStepStatus.Ok, null, null, watch.ElapsedMilliseconds);

    private static ConnectionTestStep Fail(string key, string code, Stopwatch watch) =>
        new(key, TestStepStatus.Fail, code, null, watch.ElapsedMilliseconds);

    private static ConnectionTestStep Warn(string key, string code, long? value, Stopwatch watch) =>
        new(key, TestStepStatus.Warn, code, value, watch.ElapsedMilliseconds);

    private static ConnectionTestStep Skipped(string key) => new(key, TestStepStatus.Skipped, null, null, 0);
}
