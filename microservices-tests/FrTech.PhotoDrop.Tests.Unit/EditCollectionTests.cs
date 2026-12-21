using Microsoft.Extensions.Logging.Abstractions;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Editing an existing collection: PIN stamp in the token, folder history and the "storageChanged" rejection.</summary>
public class EditCollectionTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly Guid Device = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static BeginUploadRequest Photo(string? pinToken = null) => new("IMG_0001.jpg", "image/jpeg", 3_000_000, Device, "Ola", pinToken);

    private static Task<global::PhotoDrop.Core.DTO.UploadStartDto> BeginAsync(TestEnvironment env, PhotoEvent photoEvent, BeginUploadRequest request) =>
        new BeginGuestUploadHandler(env.Guests, env.RateLimiter, env.Pins, env.Access, env.Cache, env.Options)
            .HandleAsync(new BeginGuestUpload(photoEvent.Code, TestEnvironment.Client, request), None);

    private static CompleteGuestUploadHandler Complete(TestEnvironment env) =>
        new(env.Guests, env.Access, env.Cache, NullLogger<CompleteGuestUploadHandler>.Instance);

    private static void ChangeRules(PhotoEvent photoEvent, string? pinHash, DateTime now) =>
        photoEvent.Update(photoEvent.Name, photoEvent.EventDate, photoEvent.OrganizerLabel, photoEvent.Greeting,
            new EventRules(photoEvent.ClosesAt, photoEvent.GuestNameMode, photoEvent.PerDeviceLimit, photoEvent.AllowVideos, pinHash, photoEvent.NotifyOwner),
            false, now);

    private static void SwitchFolder(TestEnvironment env, PhotoEvent photoEvent, string folderId, string name)
    {
        var connection = env.Connection();
        connection.ChooseFolder(folderId, name, "https://drive.google.com/drive/folders/" + folderId);
        connection.Tested(new ConnectionTestResult(true, env.Now, []));
        photoEvent.Storage!.Connect(connection, env.Now);
    }

    [Fact]
    public async Task Pin_token_stops_working_after_the_pin_is_changed_or_switched_off()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(pin: "4821");
        var token = await new VerifyPinHandler(env.Guests, env.RateLimiter, env.Pins)
            .HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "4821", Device), None);
        await BeginAsync(env, photoEvent, Photo(token.PinToken));

        var oldHash = photoEvent.PinHash;
        ChangeRules(photoEvent, oldHash + "x", env.Now);
        await Assert.ThrowsAsync<PinRequiredException>(() => BeginAsync(env, photoEvent, Photo(token.PinToken)));

        ChangeRules(photoEvent, null, env.Now);
        // Without a PIN nothing is asked for.
        await BeginAsync(env, photoEvent, Photo());
    }

    [Fact]
    public async Task Finishing_after_the_folder_changed_is_rejected_without_deleting_the_file()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var start = await BeginAsync(env, photoEvent, Photo());
        Assert.Equal(ScriptedStorage.FolderId, env.Events.Uploads.Single().FolderId);

        SwitchFolder(env, photoEvent, "folder-2", "Nowy");

        await Assert.ThrowsAsync<StorageChangedException>(() =>
            Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device), None));
        var upload = env.Events.Uploads.Single();
        Assert.Equal(UploadStatus.Rejected, upload.Status);
        Assert.Equal("storageChanged", upload.RejectReason);
        Assert.Empty(env.Storage.Deleted);
    }

    [Fact]
    public async Task Previous_folder_is_remembered_and_old_photos_leave_the_gallery_counters()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var start = await BeginAsync(env, photoEvent, Photo());
        await Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device), None);
        Assert.Equal(1, (await env.Events.GetStatsAsync(photoEvent.Id, None)).Photos);

        SwitchFolder(env, photoEvent, "folder-2", "Nowy");

        var storage = photoEvent.Storage!;
        Assert.Equal("folder-2", storage.FolderId);
        Assert.Equal(ScriptedStorage.FolderId, storage.PreviousFolderId);
        Assert.Equal("Wesele", storage.PreviousFolderName);
        Assert.Equal(0, (await env.Events.GetStatsAsync(photoEvent.Id, None)).Photos);
        Assert.Equal(1, await env.Events.CountFolderUploadsAsync(photoEvent.Id, ScriptedStorage.FolderId, None));
        // The device limit still counts every upload.
        Assert.Equal(1, await env.Events.CountDoneDeviceUploadsAsync(photoEvent.Id, Device, None));
    }

    [Fact]
    public async Task Connecting_the_same_folder_again_keeps_no_history()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();

        photoEvent.Storage!.Connect(env.Connection(), env.Now);

        Assert.Null(photoEvent.Storage.PreviousFolderId);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    [Fact]
    public async Task Deleting_the_cover_of_an_archived_collection_is_refused_before_the_cloud_file_is_touched()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        await new SetCoverHandler(env.EventServices, env.Access).HandleAsync(new SetCover(TestEnvironment.Owner, photoEvent.Id, Png), None);
        var cover = photoEvent.CoverFileId;
        Assert.NotNull(cover);
        await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);
        await new ArchiveEventHandler(env.EventServices).HandleAsync(new ArchiveEvent(TestEnvironment.Owner, photoEvent.Id), None);

        await Assert.ThrowsAsync<EventArchivedException>(() =>
            new DeleteCoverHandler(env.EventServices, env.Access, NullLogger<DeleteCoverHandler>.Instance)
                .HandleAsync(new DeleteCover(TestEnvironment.Owner, photoEvent.Id), None));

        Assert.Empty(env.Storage.Deleted);
        Assert.Equal(cover, photoEvent.CoverFileId);
    }

    [Fact]
    public async Task Setting_the_cover_of_an_archived_collection_writes_no_file()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);
        await new ArchiveEventHandler(env.EventServices).HandleAsync(new ArchiveEvent(TestEnvironment.Owner, photoEvent.Id), None);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new SetCoverHandler(env.EventServices, env.Access).HandleAsync(new SetCover(TestEnvironment.Owner, photoEvent.Id, Png), None));

        Assert.Empty(env.Storage.Written);
        Assert.Null(photoEvent.CoverFileId);
    }

    [Fact]
    public async Task Upload_with_unknown_folder_is_never_finished_as_a_file_of_the_current_folder()
    {
        // After aligning an old database an upload may have an empty FolderId (folder not provable).
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = new Upload(photoEvent.Id, Device, "Ola", "IMG_0001.jpg", "image/jpeg", 3_000_000, UploadMode.Direct, string.Empty, env.Now);
        env.Events.Uploads.Add(upload);

        await Assert.ThrowsAsync<StorageChangedException>(() =>
            Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, upload.Id, Device), None));
        Assert.Equal(UploadStatus.Rejected, upload.Status);
        Assert.Empty(env.Storage.Deleted);
    }
}
