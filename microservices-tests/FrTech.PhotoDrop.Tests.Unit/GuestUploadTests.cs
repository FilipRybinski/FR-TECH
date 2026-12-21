using Microsoft.Extensions.Logging.Abstractions;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Exceptions;
using PhotoDrop.Core.Storage;

namespace FrTech.PhotoDrop.Tests.Unit;

/// <summary>Guest page: limits, PIN, file checks and the server-side verification in <c>complete</c> (§ 4.4).</summary>
public class GuestUploadTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly Guid Device = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static BeginGuestUploadHandler Begin(TestEnvironment env) =>
        new(env.Guests, env.RateLimiter, env.Pins, env.Access, env.Cache, env.Options);

    private static CompleteGuestUploadHandler Complete(TestEnvironment env) =>
        new(env.Guests, env.Access, env.Cache, NullLogger<CompleteGuestUploadHandler>.Instance);

    private static BeginUploadRequest Photo(long size = 3_000_000, string mime = "image/jpeg", string? guest = "Ola", string? pinToken = null,
        Guid? device = null) =>
        new("IMG_0001.jpg", mime, size, device ?? Device, guest, pinToken);

    private static Task<global::PhotoDrop.Core.DTO.UploadStartDto> BeginAsync(TestEnvironment env, PhotoEvent photoEvent,
        BeginUploadRequest request, string client = TestEnvironment.Client) =>
        Begin(env).HandleAsync(new BeginGuestUpload(photoEvent.Code, client, request), None);

    [Fact]
    public async Task Happy_path_starts_a_direct_upload_and_complete_counts_it()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(perDevice: 10);

        var start = await BeginAsync(env, photoEvent, Photo());
        Assert.Equal("direct", start.Mode);
        Assert.Equal(env.Storage.SessionUrl, start.UploadUrl);

        var done = await Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device), None);

        Assert.Equal("done", done.Status);
        Assert.Equal(1, done.UploadedCount);
        Assert.Equal(9, done.Remaining);
        Assert.Equal(1, photoEvent.UnnotifiedUploads);
        var upload = env.Events.Uploads.Single();
        Assert.Equal(UploadStatus.Done, upload.Status);
        Assert.Equal("file-1", upload.DriveFileId);
        Assert.Equal("IMG_0001.jpg", upload.OriginalName);
    }

    [Fact]
    public async Task Cloud_file_name_uses_time_and_guest_name_only()
    {
        var name = GuestFiles.CloudName(new DateTime(2026, 6, 14, 18, 30, 5), "Ola/../../x\n", Guid.Parse("00000000-0000-0000-0000-0000000abcde"), "image/heic");

        Assert.Equal("20260614-183005_Olax_0abcde.heic", name);
        Assert.Equal("passwd", GuestFiles.CleanOriginalName("../../etc/passwd"));
    }

    [Theory]
    [InlineData("size")]
    [InlineData("type")]
    [InlineData("folder")]
    public async Task Complete_rejects_and_deletes_a_file_that_differs_from_the_declaration(string reason)
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        env.Storage.Find = spec => reason switch
        {
            "size" => new StoredFile("bad-file", spec.Size + 10, spec.MimeType, spec.FolderId, null),
            "type" => new StoredFile("bad-file", spec.Size, "application/x-msdownload", spec.FolderId, null),
            _ => new StoredFile("bad-file", spec.Size, spec.MimeType, "other-folder", null),
        };
        var start = await BeginAsync(env, photoEvent, Photo());

        var error = await Assert.ThrowsAsync<UploadRejectedException>(() =>
            Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device), None));

        Assert.Equal(reason, error.Details["rejectReason"]);
        Assert.Equal(["bad-file"], env.Storage.Deleted);
        Assert.Equal(UploadStatus.Rejected, env.Events.Uploads.Single().Status);
        Assert.Equal(0, photoEvent.UnnotifiedUploads);
    }

    [Fact]
    public async Task Complete_before_the_file_arrived_is_409_and_another_device_cannot_complete()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var start = await BeginAsync(env, photoEvent, Photo());

        await Assert.ThrowsAsync<UploadNotFoundException>(() =>
            Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Guid.NewGuid()), None));

        env.Storage.Find = _ => null;
        await Assert.ThrowsAsync<UploadNotFinishedException>(() =>
            Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device), None));
    }

    [Fact]
    public async Task Upload_started_before_closing_can_finish_within_30_minutes()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        var start = await BeginAsync(env, photoEvent, Photo());
        env.Time.Advance(TimeSpan.FromMinutes(1));
        await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, photoEvent.Id, false), None);

        await Assert.ThrowsAsync<EventClosedException>(() => BeginAsync(env, photoEvent, Photo()));
        env.Time.Advance(TimeSpan.FromMinutes(20));
        var done = await Complete(env).HandleAsync(new CompleteGuestUpload(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device), None);
        Assert.Equal("done", done.Status);
    }

    [Fact]
    public async Task Disallowed_type_too_large_file_and_video_when_off_are_refused()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(allowVideos: false);

        await Assert.ThrowsAsync<FileTypeNotAllowedException>(() => BeginAsync(env, photoEvent, Photo(mime: "application/pdf")));
        await Assert.ThrowsAsync<FileTypeNotAllowedException>(() => BeginAsync(env, photoEvent, Photo(mime: "video/mp4")));
        var tooLarge = await Assert.ThrowsAsync<FileTooLargeException>(() => BeginAsync(env, photoEvent, Photo(size: 26L * 1024 * 1024)));
        Assert.Equal(400, tooLarge.StatusCode);
        Assert.Empty(env.Events.Uploads);
    }

    [Fact]
    public async Task Per_device_limit_counts_started_and_finished_uploads()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(perDevice: 2);
        await BeginAsync(env, photoEvent, Photo());
        await BeginAsync(env, photoEvent, Photo());

        var error = await Assert.ThrowsAsync<DeviceLimitReachedException>(() => BeginAsync(env, photoEvent, Photo()));
        Assert.Equal(403, error.StatusCode);
        // Another phone still can.
        await BeginAsync(env, photoEvent, Photo(device: Guid.NewGuid()));
    }

    [Fact]
    public async Task Guest_name_required_and_hidden_modes()
    {
        var env = new TestEnvironment();
        var required = await env.CreateEventAsync(guestNameMode: "required");
        await Assert.ThrowsAsync<GuestNameRequiredException>(() => BeginAsync(env, required, Photo(guest: "  ")));

        var hidden = await env.CreateEventAsync(guestNameMode: "none");
        await BeginAsync(env, hidden, Photo(guest: "Ola"));
        Assert.Null(env.Events.Uploads.Single(u => u.EventId == hidden.Id).GuestName);
    }

    [Fact]
    public async Task Pin_protected_event_needs_a_pin_token_bound_to_the_device()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(pin: "4821");
        await Assert.ThrowsAsync<PinRequiredException>(() => BeginAsync(env, photoEvent, Photo()));

        var verify = new VerifyPinHandler(env.Guests, env.RateLimiter, env.Pins);
        var token = await verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "4821", Device), None);

        await BeginAsync(env, photoEvent, Photo(pinToken: token.PinToken));
        await Assert.ThrowsAsync<PinRequiredException>(() => BeginAsync(env, photoEvent, Photo(pinToken: token.PinToken, device: Guid.NewGuid())));

        env.Time.Advance(TimeSpan.FromHours(13));
        await Assert.ThrowsAsync<PinRequiredException>(() => BeginAsync(env, photoEvent, Photo(pinToken: token.PinToken)));
    }

    [Fact]
    public async Task Five_wrong_pins_lock_the_device_for_15_minutes()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync(pin: "4821");
        var verify = new VerifyPinHandler(env.Guests, env.RateLimiter, env.Pins);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var wrong = await Assert.ThrowsAsync<InvalidPinException>(() =>
                verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "0000", Device), None));
            Assert.Equal(5 - attempt, wrong.Details["attemptsLeft"]);
        }

        var locked = await Assert.ThrowsAsync<TooManyAttemptsException>(() =>
            verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "0000", Device), None));
        Assert.Equal(429, locked.StatusCode);
        // Even the right PIN is refused while locked.
        await Assert.ThrowsAsync<TooManyAttemptsException>(() =>
            verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "4821", Device), None));

        env.Time.Advance(TimeSpan.FromMinutes(16));
        var token = await verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "4821", Device), None);
        Assert.NotEmpty(token.PinToken);
    }

    [Fact]
    public async Task Wrong_pins_from_one_ip_are_capped_even_with_new_device_ids()
    {
        var env = new TestEnvironment();
        env.Configuration.Limits.PinAttemptsPerIp = 6;
        var photoEvent = await env.CreateEventAsync(pin: "4821");
        var verify = new VerifyPinHandler(env.Guests, env.RateLimiter, env.Pins);

        // A fresh device id every time never reaches the per-device limit of 5.
        for (var attempt = 1; attempt < 6; attempt++)
        {
            await Assert.ThrowsAsync<InvalidPinException>(() =>
                verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "0000", Guid.NewGuid()), None));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() =>
            verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "0000", Guid.NewGuid()), None));
        // The right PIN from that IP waits for the lockout too; another IP is not affected.
        await Assert.ThrowsAsync<TooManyAttemptsException>(() =>
            verify.HandleAsync(new VerifyPin(photoEvent.Code, TestEnvironment.Client, "4821", Guid.NewGuid()), None));
        var other = await verify.HandleAsync(new VerifyPin(photoEvent.Code, "198.51.100.1", "4821", Guid.NewGuid()), None);
        Assert.NotEmpty(other.PinToken);
    }

    [Fact]
    public async Task Unknown_codes_are_limited_per_ip()
    {
        var env = new TestEnvironment();
        for (var i = 0; i < env.Configuration.Limits.UnknownCodesPerMinutePerIp; i++)
        {
            await Assert.ThrowsAsync<EventNotFoundException>(() => env.Guests.FindAsync("ZZZZZZZZZZ", TestEnvironment.Client, None));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => env.Guests.FindAsync("ZZZZZZZZZZ", TestEnvironment.Client, None));
        await Assert.ThrowsAsync<EventNotFoundException>(() => env.Guests.FindAsync("ZZZZZZZZZZ", "198.51.100.1", None));
    }

    [Fact]
    public async Task Uploads_are_limited_per_ip_per_minute()
    {
        var env = new TestEnvironment();
        env.Configuration.Limits.UploadsPerMinutePerIp = 3;
        var photoEvent = await env.CreateEventAsync();
        for (var i = 0; i < 3; i++)
        {
            await BeginAsync(env, photoEvent, Photo(device: Guid.NewGuid()));
        }

        var error = await Assert.ThrowsAsync<TooManyAttemptsException>(() => BeginAsync(env, photoEvent, Photo(device: Guid.NewGuid())));
        Assert.NotNull(error.RetryAfter);
    }

    [Fact]
    public async Task Guest_page_of_closed_event_is_410_and_of_lost_cloud_503()
    {
        var env = new TestEnvironment();
        var handler = new GetGuestEventHandler(env.Guests, env.RateLimiter);
        var broken = await env.CreateEventAsync();
        broken.Storage!.Failed("TOKEN_INVALID");
        var closed = await env.CreateEventAsync();
        await new CloseEventHandler(env.EventServices).HandleAsync(new CloseEvent(TestEnvironment.Owner, closed.Id, false), None);

        var gone = await Assert.ThrowsAsync<EventClosedException>(() => handler.HandleAsync(new GetGuestEvent(closed.Code, TestEnvironment.Client), None));
        Assert.Equal(410, gone.StatusCode);
        var unavailable = await Assert.ThrowsAsync<StorageUnavailableException>(() =>
            handler.HandleAsync(new GetGuestEvent(broken.Code, TestEnvironment.Client), None));
        Assert.Equal(503, unavailable.StatusCode);
    }

    [Fact]
    public async Task Refused_token_during_upload_marks_the_cloud_lost()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        env.Storage.BeginFails = StorageErrorKind.TokenInvalid;

        await Assert.ThrowsAsync<StorageUnavailableException>(() => BeginAsync(env, photoEvent, Photo()));

        Assert.Equal(StorageStatus.Error, photoEvent.Storage!.Status);
        Assert.Empty(env.Events.Uploads);
    }

    [Fact]
    public async Task Proxy_upload_rejects_a_first_chunk_whose_bytes_do_not_match_the_type()
    {
        var storage = new ScriptedStorage(StorageProviderKey.Google) { PreferredMode = UploadMode.Proxy };
        var env = new TestEnvironment(storage);
        var photoEvent = await env.CreateEventAsync();
        var start = await BeginAsync(env, photoEvent, Photo(size: 1000));
        Assert.Equal("proxy", start.Mode);
        Assert.Null(start.UploadUrl);
        var handler = new UploadGuestChunkHandler(env.Guests, env.Access, env.Cache, NullLogger<UploadGuestChunkHandler>.Instance);

        var notJpeg = new MemoryStream("MZ this is an executable"u8.ToArray());
        await Assert.ThrowsAsync<UploadRejectedException>(() => handler.HandleAsync(
            new UploadGuestChunk(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device, 0, notJpeg, notJpeg.Length), None));
        Assert.Equal(UploadStatus.Rejected, env.Events.Uploads.Single().Status);
    }

    [Fact]
    public async Task Proxy_upload_streams_a_valid_first_chunk()
    {
        var storage = new ScriptedStorage(StorageProviderKey.Google) { PreferredMode = UploadMode.Proxy };
        var env = new TestEnvironment(storage);
        var photoEvent = await env.CreateEventAsync();
        var start = await BeginAsync(env, photoEvent, Photo(size: 100));
        var handler = new UploadGuestChunkHandler(env.Guests, env.Access, env.Cache, NullLogger<UploadGuestChunkHandler>.Instance);
        var jpeg = new byte[100];
        jpeg[0] = 0xFF; jpeg[1] = 0xD8; jpeg[2] = 0xFF;

        var progress = await handler.HandleAsync(new UploadGuestChunk(photoEvent.Code, TestEnvironment.Client, start.UploadId, Device, 0,
            new MemoryStream(jpeg), jpeg.Length), None);

        Assert.Equal(100, progress.ReceivedBytes);
    }

    [Theory]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, true)]
    [InlineData("image/png", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, false)]
    [InlineData("image/heic", new byte[] { 0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c' }, true)]
    [InlineData("video/mp4", new byte[] { 0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m' }, true)]
    [InlineData("image/jpeg", new byte[] { (byte)'M', (byte)'Z' }, false)]
    public void File_signatures(string mime, byte[] head, bool matches) => Assert.Equal(matches, FileSignatures.Matches(mime, head));

    [Fact]
    public async Task Stale_pending_uploads_expire_after_24_hours()
    {
        var env = new TestEnvironment();
        var photoEvent = await env.CreateEventAsync();
        await BeginAsync(env, photoEvent, Photo());
        var handler = new ExpireStaleUploadsHandler(env.Events, env.Time);

        env.Time.Advance(TimeSpan.FromHours(23));
        await handler.HandleAsync(new ExpireStaleUploads(), None);
        Assert.Equal(UploadStatus.Pending, env.Events.Uploads.Single().Status);

        env.Time.Advance(TimeSpan.FromHours(2));
        await handler.HandleAsync(new ExpireStaleUploads(), None);
        Assert.Equal(UploadStatus.Expired, env.Events.Uploads.Single().Status);
    }
}
