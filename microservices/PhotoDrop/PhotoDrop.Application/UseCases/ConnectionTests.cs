using Microsoft.Extensions.Options;
using PhotoDrop.Application.Mapping;
using PhotoDrop.Application.Services;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Storage;
using Shared.Core.Abstractions;

namespace PhotoDrop.Application.UseCases;

// The connection test of § 4.7 for a wizard connection (pending-connections/{id}/test) and an event (events/{id}/storage/test).

public sealed record StartConnectionTest(Guid UserId, TestTarget Target, Guid TargetId, long? Size) : IQuery<TestStartDto>;

public sealed record CompleteConnectionTest(Guid UserId, TestTarget Target, Guid TargetId, Guid TestId, bool BrowserOk,
    long? DurationMs) : IQuery<TestResultDto>;

/// <summary>Variant B of step 4: one chunk of the test image through PhotoDrop.</summary>
public sealed record UploadTestChunk(Guid UserId, TestTarget Target, Guid TargetId, Guid TestId, long Offset, Stream Body,
    long Length) : IQuery<UploadProgressDto>;

/// <summary>What a test runs against: credentials, scopes, folder and how to store the result.</summary>
internal sealed record TestSubject(ICloudCredentials Credentials, string Scopes, string? FolderId, string FolderName,
    Action<StorageFolder> FolderResolved, Action<ConnectionTestResult> Tested, Func<CancellationToken, Task> SaveAsync);

/// <summary>Finds the subject of a test for its owner.</summary>
public sealed class TestSubjects(PendingConnections pending, IPendingConnectionRepository connections, IPhotoEventRepository events)
{
    internal async Task<TestSubject> GetAsync(Guid userId, TestTarget target, Guid targetId, CancellationToken cancellationToken)
    {
        if (target == TestTarget.Pending)
        {
            var connection = await pending.GetAsync(userId, targetId, cancellationToken);
            if (connection.FolderName is not { } folderName)
            {
                throw new FolderRequiredException();
            }

            return new TestSubject(connection, connection.Scopes, connection.FolderId, folderName, connection.FolderResolved,
                connection.Tested, connections.SaveChangesAsync);
        }

        var photoEvent = await events.GetOwnedAsync(userId, targetId, cancellationToken) ?? throw new EventNotFoundException();
        if (!photoEvent.IsActive || photoEvent.Storage is not { HasToken: true } storage)
        {
            throw new InvalidEventStateException(photoEvent.Status, "test the connection of");
        }

        return new TestSubject(storage, storage.Scopes, storage.FolderId, storage.FolderName, _ => { }, storage.Tested,
            events.SaveChangesAsync);
    }
}

public sealed class StartConnectionTestHandler(
    TestSubjects subjects,
    ConnectionTester tester,
    RateLimiter rateLimiter,
    IOptions<PhotoDropConfiguration> options) : IQueryHandler<StartConnectionTest, TestStartDto>
{
    public async Task<TestStartDto> HandleAsync(StartConnectionTest command, CancellationToken cancellationToken)
    {
        var limits = options.Value.Limits;
        await rateLimiter.HitAsync($"test:{command.UserId}", limits.TestsPerWindow, limits.TestWindow, cancellationToken);
        var subject = await subjects.GetAsync(command.UserId, command.Target, command.TargetId, cancellationToken);
        var size = Math.Clamp(command.Size ?? ConnectionTester.DefaultTestSize, 1, ConnectionTester.MaxTestSize);

        var start = await tester.StartAsync(command.UserId, command.Target, command.TargetId, subject.Credentials, subject.Scopes,
            subject.FolderId, subject.FolderName, size, subject.FolderResolved, cancellationToken);
        if (start.Result is { } result)
        {
            subject.Tested(result);
        }

        await subject.SaveAsync(cancellationToken);

        BrowserUploadDto? browser = start.Upload is { } upload
            ? new BrowserUploadDto(upload.Mode.ToString().ToLowerInvariant(), upload.Url, upload.Method, upload.Headers, size,
                upload.ChunkSize, upload.Mode == Core.Enums.UploadMode.Proxy ? ProxyPath(command, start.TestId) : null)
            : null;
        return new TestStartDto(start.TestId, start.Steps.Select(s => s.ToDto()).ToList(), browser, start.Result?.ToDto());
    }

    private static string ProxyPath(StartConnectionTest command, Guid testId) => command.Target == TestTarget.Pending
        ? $"/PhotoDrop/pending-connections/{command.TargetId}/test/{testId}/chunks"
        : $"/PhotoDrop/events/{command.TargetId}/storage/test/{testId}/chunks";
}

public sealed class CompleteConnectionTestHandler(TestSubjects subjects, ConnectionTester tester)
    : IQueryHandler<CompleteConnectionTest, TestResultDto>
{
    public async Task<TestResultDto> HandleAsync(CompleteConnectionTest command, CancellationToken cancellationToken)
    {
        var state = await tester.GetStateAsync(command.UserId, command.TestId, command.Target, command.TargetId, cancellationToken);
        var subject = await subjects.GetAsync(command.UserId, command.Target, command.TargetId, cancellationToken);
        var result = await tester.CompleteAsync(state, subject.Credentials, command.BrowserOk, command.DurationMs ?? 0, cancellationToken);
        subject.Tested(result);
        await subject.SaveAsync(cancellationToken);
        return result.ToDto();
    }
}

public sealed class UploadTestChunkHandler(TestSubjects subjects, ConnectionTester tester, StorageAccess access)
    : IQueryHandler<UploadTestChunk, UploadProgressDto>
{
    public async Task<UploadProgressDto> HandleAsync(UploadTestChunk command, CancellationToken cancellationToken)
    {
        var state = await tester.GetStateAsync(command.UserId, command.TestId, command.Target, command.TargetId, cancellationToken);
        var providerState = tester.ProviderState(state) ?? throw new TestNotFoundException();
        var subject = await subjects.GetAsync(command.UserId, command.Target, command.TargetId, cancellationToken);
        var token = await StorageCalls.RunAsync(() => access.AccessTokenAsync(subject.Credentials, cancellationToken));
        var result = await StorageCalls.RunAsync(() => access.Provider(subject.Credentials.Provider)
            .UploadChunkAsync(token, providerState, command.Offset, state.Size, command.Body, command.Length, cancellationToken));
        return new UploadProgressDto(result.ReceivedBytes);
    }
}
