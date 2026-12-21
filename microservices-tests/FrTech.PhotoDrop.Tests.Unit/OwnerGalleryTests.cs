using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PhotoDrop.Api.Controllers;
using PhotoDrop.Application.Mapping;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Application.Validators;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Owner gallery: event list filter, upload DTO, thumbnail and preview, bulk delete (plan B1, B2, B4, B5, B6).</summary>
public class OwnerGalleryTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly Guid Device = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Stranger = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private static async Task<PhotoEvent> EventWithStatusAsync(TestEnvironment env, string name)
    {
        var photoEvent = await env.CreateEventAsync();
        switch (name)
        {
            case "closed":
                photoEvent.Close(false, env.Now);
                break;
            case "archived":
                photoEvent.Close(true, env.Now);
                break;
        }

        return photoEvent;
    }

    private static Upload DoneUpload(TestEnvironment env, PhotoEvent photoEvent, string fileId, string name = "IMG_0001.jpg")
    {
        var upload = new Upload(photoEvent.Id, Device, "Ola", name, "image/jpeg", 1000, UploadMode.Direct, ScriptedStorage.FolderId, env.Now);
        upload.Complete(fileId, "https://drive.google.com/file/" + fileId, env.Now.AddSeconds(5));
        env.Events.AddUpload(upload);
        return upload;
    }

    // ---- B2: list filter

    [Theory]
    [InlineData(null, new[] { "active", "closed", "archived" })]
    [InlineData("all", new[] { "active", "closed", "archived" })]
    [InlineData("active", new[] { "active" })]
    [InlineData("ended", new[] { "closed", "archived" })]
    [InlineData("closed", new[] { "closed" })]
    [InlineData("archived", new[] { "archived" })]
    public async Task List_filter_maps_status_values_to_event_states(string? status, string[] expected)
    {
        var env = new TestEnvironment();
        await EventWithStatusAsync(env, "active");
        await EventWithStatusAsync(env, "closed");
        await EventWithStatusAsync(env, "archived");

        var page = await new ListEventsHandler(env.EventServices).HandleAsync(new ListEvents(TestEnvironment.Owner, status, null, null, null), None);

        Assert.Equal(expected.Order(), page.Items.Select(i => i.Status).Order());
        Assert.Equal(new EventCountsDto(1, 1, 1), page.Counts);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("all", true)]
    [InlineData("active", true)]
    [InlineData("ended", true)]
    [InlineData("closed", true)]
    [InlineData("archived", true)]
    [InlineData("ALL", false)]
    [InlineData("deleted", false)]
    [InlineData("", false)]
    public void List_filter_accepts_only_known_values(string? status, bool valid) => Assert.Equal(valid, EventListFilter.IsValid(status));

    // ---- B1: upload DTO

    [Fact]
    public async Task Upload_dto_carries_the_original_name_and_completion_time()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1", "<b>Zdjęcie z wesela</b>.jpg");

        var dto = upload.ToDto();

        Assert.Equal("<b>Zdjęcie z wesela</b>.jpg", dto.FileName);
        Assert.Equal(env.Now.AddSeconds(5), dto.CompletedAt);
        Assert.Equal("done", dto.Status);
        Assert.Equal("Ola", dto.GuestName);
    }

    [Fact]
    public async Task Pending_upload_has_no_completion_time_in_the_list()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var pending = new Upload(photoEvent.Id, Device, null, "IMG_2.jpg", "image/jpeg", 10, UploadMode.Direct, ScriptedStorage.FolderId, env.Now);

        Assert.Null(pending.ToDto().CompletedAt);
        Assert.Equal("IMG_2.jpg", pending.ToDto().FileName);
    }

    // ---- B4: preview

    private static GetPreviewHandler Preview(TestEnvironment env) => new(env.EventServices, env.Access);

    [Fact]
    public async Task Preview_of_a_finished_upload_asks_the_cloud_for_the_preview_not_the_thumbnail()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");

        await using var picture = await Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, photoEvent.Id, upload.Id), None);

        Assert.NotNull(picture);
        Assert.Equal(["preview:file-1"], env.Storage.PictureRequests);
    }

    [Fact]
    public async Task Preview_of_a_foreign_event_or_upload_is_404_without_asking_the_cloud()
    {
        var env = new TestEnvironment();
        var mine = await env.CreateEventAsync();
        var other = await env.CreateEventAsync(env.Connection(owner: Stranger, subject: "other"));
        var foreignUpload = DoneUpload(env, other, "file-x");
        var ownUpload = DoneUpload(env, mine, "file-1");

        await Assert.ThrowsAsync<EventNotFoundException>(() =>
            Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, other.Id, foreignUpload.Id), None));
        await Assert.ThrowsAsync<UploadNotFoundException>(() =>
            Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, mine.Id, foreignUpload.Id), None));
        await Assert.ThrowsAsync<UploadNotFoundException>(() =>
            Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, mine.Id, Guid.NewGuid()), None));

        Assert.Empty(env.Storage.PictureRequests);
        Assert.NotNull(ownUpload);
    }

    [Fact]
    public async Task Preview_and_thumbnail_are_empty_once_the_event_is_closed_or_has_no_token()
    {
        var env = new TestEnvironment();
        var closed = await env.CreateEventAsync();
        var closedUpload = DoneUpload(env, closed, "file-1");
        closed.Close(false, env.Now);
        var forgotten = await env.CreateEventAsync(env.Connection(subject: "s2"));
        var forgottenUpload = DoneUpload(env, forgotten, "file-2");
        forgotten.Storage!.ForgetToken();

        Assert.Null(await Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, closed.Id, closedUpload.Id), None));
        Assert.Null(await Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, forgotten.Id, forgottenUpload.Id), None));
        Assert.Null(await new GetThumbnailHandler(env.EventServices, env.Access)
            .HandleAsync(new GetThumbnail(TestEnvironment.Owner, closed.Id, closedUpload.Id), None));
        Assert.Empty(env.Storage.PictureRequests);
    }

    [Theory]
    [InlineData(UploadStatus.Pending)]
    [InlineData(UploadStatus.Deleted)]
    public async Task Preview_of_an_unfinished_or_deleted_upload_is_empty(UploadStatus status)
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        if (status == UploadStatus.Deleted)
        {
            upload.MarkDeleted(env.Now);
        }
        else
        {
            env.Events.Uploads.Remove(upload);
            upload = new Upload(photoEvent.Id, Device, null, "a.jpg", "image/jpeg", 10, UploadMode.Direct, ScriptedStorage.FolderId, env.Now);
            env.Events.AddUpload(upload);
        }

        Assert.Null(await Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, photoEvent.Id, upload.Id), None));
        Assert.Empty(env.Storage.PictureRequests);
    }

    [Theory]
    [InlineData(StorageErrorKind.NotFound)]
    [InlineData(StorageErrorKind.Failed)]
    [InlineData(StorageErrorKind.TokenInvalid)]
    public async Task Cloud_failure_while_reading_the_preview_is_an_empty_answer(StorageErrorKind kind)
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        env.Storage.PictureFails = kind;

        Assert.Null(await Preview(env).HandleAsync(new GetPreview(TestEnvironment.Owner, photoEvent.Id, upload.Id), None));
    }

    // ---- B5: cache headers and image types

    private static EventsController Controller(Guid user) => new()
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], "test")),
            },
        },
    };

    [Fact]
    public async Task Thumbnail_and_preview_are_private_no_store()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        var thumbnailController = Controller(TestEnvironment.Owner);
        var previewController = Controller(TestEnvironment.Owner);

        var thumbnail = await thumbnailController.Thumbnail(photoEvent.Id, upload.Id, new GetThumbnailHandler(env.EventServices, env.Access), None);
        var preview = await previewController.Preview(photoEvent.Id, upload.Id, Preview(env), None);

        Assert.IsType<FileStreamResult>(thumbnail);
        Assert.IsType<FileStreamResult>(preview);
        Assert.Equal("private, no-store", thumbnailController.Response.Headers.CacheControl.ToString());
        Assert.Equal("private, no-store", previewController.Response.Headers.CacheControl.ToString());
        Assert.Equal("image/jpeg", ((FileStreamResult)preview).ContentType);
    }

    [Fact]
    public async Task Missing_picture_is_404()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        photoEvent.Close(false, env.Now);

        var result = await Controller(TestEnvironment.Owner).Preview(photoEvent.Id, upload.Id, Preview(env), None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Theory]
    [InlineData("image/jpeg", "image/jpeg")]
    [InlineData("IMAGE/PNG; charset=x", "image/png")]
    [InlineData("image/svg+xml", "application/octet-stream")]
    [InlineData("text/html", "application/octet-stream")]
    [InlineData(null, "application/octet-stream")]
    public void Only_raster_images_are_served_inline(string? type, string expected) =>
        Assert.Equal(expected, PhotoDropControllerBase.SafeImageType(type));

    // ---- B6: bulk delete

    private static DeleteUploadsHandler Delete(TestEnvironment env) => new(env.EventServices, env.Access);

    private static Task<DeleteUploadsResultDto> DeleteAsync(TestEnvironment env, Guid eventId, params Guid[] ids) =>
        Delete(env).HandleAsync(new DeleteUploads(TestEnvironment.Owner, eventId, ids), None);

    [Fact]
    public async Task Bulk_delete_removes_files_in_the_cloud_and_marks_uploads_deleted()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var uploads = Enumerable.Range(1, 10).Select(i => DoneUpload(env, photoEvent, $"file-{i}")).ToList();
        var saves = env.Events.Saves;

        var result = await DeleteAsync(env, photoEvent.Id, uploads.Select(u => u.Id).ToArray());

        Assert.Equal(uploads.Select(u => u.Id), result.Deleted);
        Assert.Empty(result.Failed);
        Assert.All(uploads, u => Assert.Equal(UploadStatus.Deleted, u.Status));
        Assert.Equal(uploads.Select(u => u.DriveFileId).Order(), env.Storage.Deleted.Order());
        Assert.Equal(saves + 1, env.Events.Saves);
    }

    [Fact]
    public async Task Bulk_delete_of_foreign_and_unknown_ids_says_notFound_and_touches_nothing()
    {
        var env = new TestEnvironment();
        var mine = await env.CreateEventAsync();
        var other = await env.CreateEventAsync(env.Connection(owner: Stranger, subject: "other"));
        var secondOfMine = await env.CreateEventAsync(env.Connection(subject: "s2"));
        var own = DoneUpload(env, mine, "file-1");
        var foreign = DoneUpload(env, other, "file-x");
        var sameOwnerOtherEvent = DoneUpload(env, secondOfMine, "file-y");
        var unknown = Guid.NewGuid();

        var result = await DeleteAsync(env, mine.Id, foreign.Id, own.Id, sameOwnerOtherEvent.Id, unknown);

        Assert.Equal([own.Id], result.Deleted);
        Assert.Equal([foreign.Id, sameOwnerOtherEvent.Id, unknown], result.Failed.Select(f => f.Id));
        Assert.All(result.Failed, f => Assert.Equal("notFound", f.Code));
        Assert.Equal(["file-1"], env.Storage.Deleted);
        Assert.Equal(UploadStatus.Done, foreign.Status);
        Assert.Equal(UploadStatus.Done, sameOwnerOtherEvent.Status);
    }

    [Fact]
    public async Task Bulk_delete_in_a_foreign_event_is_404_for_the_whole_request()
    {
        var env = new TestEnvironment();
        var other = await env.CreateEventAsync(env.Connection(owner: Stranger, subject: "other"));
        var foreign = DoneUpload(env, other, "file-x");

        await Assert.ThrowsAsync<EventNotFoundException>(() => DeleteAsync(env, other.Id, foreign.Id));
        await Assert.ThrowsAsync<EventNotFoundException>(() => DeleteAsync(env, Guid.NewGuid(), foreign.Id));

        Assert.Empty(env.Storage.Deleted);
        Assert.Equal(UploadStatus.Done, foreign.Status);
    }

    [Fact]
    public async Task Bulk_delete_in_a_closed_event_is_refused_and_keeps_the_files()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        photoEvent.Close(false, env.Now);

        var error = await Assert.ThrowsAsync<InvalidEventStateException>(() => DeleteAsync(env, photoEvent.Id, upload.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Empty(env.Storage.Deleted);
        Assert.Equal(UploadStatus.Done, upload.Status);
    }

    [Fact]
    public async Task Bulk_delete_without_a_token_is_refused()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        photoEvent.Storage!.ForgetToken();

        await Assert.ThrowsAsync<InvalidEventStateException>(() => DeleteAsync(env, photoEvent.Id, upload.Id));

        Assert.Equal(UploadStatus.Done, upload.Status);
    }

    [Fact]
    public async Task Bulk_delete_reports_each_failure_and_keeps_those_uploads()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var ok = DoneUpload(env, photoEvent, "file-ok");
        var gone = DoneUpload(env, photoEvent, "file-gone");
        var full = DoneUpload(env, photoEvent, "file-full");
        var denied = DoneUpload(env, photoEvent, "file-denied");
        env.Storage.DeleteFailsFor["file-gone"] = StorageErrorKind.NotFound;
        env.Storage.DeleteFailsFor["file-full"] = StorageErrorKind.Failed;
        env.Storage.DeleteFailsFor["file-denied"] = StorageErrorKind.ScopeMismatch;

        var result = await DeleteAsync(env, photoEvent.Id, ok.Id, full.Id, gone.Id, denied.Id);

        Assert.Equal([ok.Id, gone.Id], result.Deleted);
        Assert.Equal([new UploadDeleteFailureDto(full.Id, "storageError"), new UploadDeleteFailureDto(denied.Id, "storageUnavailable")], result.Failed);
        Assert.Equal(UploadStatus.Deleted, ok.Status);
        Assert.Equal(UploadStatus.Deleted, gone.Status);
        Assert.Equal(UploadStatus.Done, full.Status);
        Assert.Equal(UploadStatus.Done, denied.Status);
    }

    [Fact]
    public async Task Bulk_delete_with_a_broken_connection_fails_every_cloud_file_as_unavailable()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var first = DoneUpload(env, photoEvent, "file-1");
        var second = DoneUpload(env, photoEvent, "file-2");
        env.Storage.RefreshFails = true;

        var result = await DeleteAsync(env, photoEvent.Id, first.Id, second.Id);

        Assert.Empty(result.Deleted);
        Assert.All(result.Failed, f => Assert.Equal("storageUnavailable", f.Code));
        Assert.Equal(2, result.Failed.Count);
        Assert.Equal(UploadStatus.Done, first.Status);
    }

    [Fact]
    public async Task Bulk_delete_of_a_mixed_batch_with_a_token_error_matches_the_saved_state()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var inCloud = DoneUpload(env, photoEvent, "file-1");
        var local = new Upload(photoEvent.Id, Device, "Ola", "IMG_0002.jpg", "image/jpeg", 1000, UploadMode.Direct, ScriptedStorage.FolderId, env.Now);
        env.Events.AddUpload(local);
        env.Storage.RefreshFails = true;
        var saves = env.Events.Saves;

        var result = await DeleteAsync(env, photoEvent.Id, inCloud.Id, local.Id);

        // The record without a cloud file is really deleted and saved; the cloud one stays and is reported as failed.
        Assert.Equal([local.Id], result.Deleted);
        Assert.Equal([new UploadDeleteFailureDto(inCloud.Id, "storageUnavailable")], result.Failed);
        Assert.Equal(UploadStatus.Deleted, local.Status);
        Assert.Equal(UploadStatus.Done, inCloud.Status);
        Assert.Equal(saves + 1, env.Events.Saves);
        Assert.Empty(env.Storage.Deleted);
    }

    [Fact]
    public async Task Bulk_delete_is_idempotent_for_already_deleted_uploads()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var upload = DoneUpload(env, photoEvent, "file-1");
        upload.MarkDeleted(env.Now);

        var result = await DeleteAsync(env, photoEvent.Id, upload.Id);

        Assert.Equal([upload.Id], result.Deleted);
        Assert.Empty(env.Storage.Deleted);
    }

    [Fact]
    public async Task Bulk_delete_of_100_runs_at_most_four_cloud_calls_at_a_time()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var uploads = Enumerable.Range(1, 100).Select(i => DoneUpload(env, photoEvent, $"file-{i}")).ToList();
        env.Storage.DeleteDelay = TimeSpan.FromMilliseconds(5);

        var result = await DeleteAsync(env, photoEvent.Id, uploads.Select(u => u.Id).ToArray());

        Assert.Equal(100, result.Deleted.Count);
        Assert.InRange(env.Storage.MaxConcurrentDeletes, 2, DeleteUploadsHandler.MaxParallel);
    }

    [Fact]
    public async Task Bulk_delete_request_is_validated()
    {
        var validator = new DeleteUploadsRequestValidator();
        var ids = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToList();
        var one = Guid.NewGuid();

        Assert.True((await validator.ValidateAsync(new DeleteUploadsRequest(ids.Take(100).ToList()))).IsValid);
        Assert.True((await validator.ValidateAsync(new DeleteUploadsRequest([one]))).IsValid);
        Assert.False((await validator.ValidateAsync(new DeleteUploadsRequest(ids))).IsValid);
        Assert.False((await validator.ValidateAsync(new DeleteUploadsRequest([]))).IsValid);
        Assert.False((await validator.ValidateAsync(new DeleteUploadsRequest([one, one]))).IsValid);
        Assert.False((await validator.ValidateAsync(new DeleteUploadsRequest([Guid.Empty]))).IsValid);
        Assert.False((await validator.ValidateAsync(new DeleteUploadsRequest(null!))).IsValid);
        Assert.Equal(ValidationCodes.InvalidValue,
            (await validator.ValidateAsync(new DeleteUploadsRequest([]))).Errors.Single().ErrorCode);
    }
}
