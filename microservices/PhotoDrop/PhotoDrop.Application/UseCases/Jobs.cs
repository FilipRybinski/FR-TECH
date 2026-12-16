using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.Services;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Entities;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Resources;
using PhotoDrop.Core.Storage;
using Shared.Core.Abstractions;

namespace PhotoDrop.Application.UseCases;

// Background work of § 4.1, called by the hosted services in Infrastructure (one instance at a time).

/// <summary>
/// The owner's notifications: a key and parameters, which Notification turns into the text in the language of the owner's
/// account. The Polish text next to them is only the fallback for a receiver that does not know the key.
/// </summary>
internal static class OwnerTexts
{
    public const string AutoClosedKey = "photodrop.auto-closed";
    public const string NewPhotosKey = "photodrop.new-photos";
    public const string StorageLostKey = "photodrop.storage-lost";
    public const string LowSpaceKey = "photodrop.low-space";

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl");

    public static OwnerMessage AutoClosed(string eventName) => Message(AutoClosedKey, "Notify_AutoClosed", eventName);

    public static OwnerMessage NewPhotos(int count, string eventName) =>
        Message(NewPhotosKey, "Notify_NewPhotos", eventName, count);

    public static OwnerMessage StorageLost(string eventName) => Message(StorageLostKey, "Notify_StorageLost", eventName);

    public static OwnerMessage LowSpace(string eventName) => Message(LowSpaceKey, "Notify_LowSpace", eventName);

    private static OwnerMessage Message(string key, string resource, string eventName, int? count = null)
    {
        var parameters = new Dictionary<string, string> { ["name"] = eventName };
        if (count is { } number)
        {
            parameters["count"] = number.ToString(CultureInfo.InvariantCulture);
        }

        var text = count is { } photos
            ? string.Format(Polish, PhotoDropMessages.ResourceManager.GetString(resource + "Text", Polish)!, photos, eventName)
            : string.Format(Polish, PhotoDropMessages.ResourceManager.GetString(resource + "Text", Polish)!, eventName);
        return new OwnerMessage(key, parameters, PhotoDropMessages.ResourceManager.GetString(resource + "Title", Polish)!, text);
    }

    public static string EventLink(Guid eventId) => $"/app/photo-drop/{eventId}";
}

/// <summary>Closes events whose <c>closesAt</c> passed and tells their owners.</summary>
public sealed record AutoCloseEvents : ICommand;

public sealed class AutoCloseEventsHandler(IPhotoEventRepository events, IOwnerNotifier notifier, IPhotoDropCache cache,
    TimeProvider timeProvider) : ICommandHandler<AutoCloseEvents>
{
    public async Task HandleAsync(AutoCloseEvents command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var due = await events.ListDueForAutoCloseAsync(now, 100, cancellationToken);
        foreach (var photoEvent in due.Where(e => e.CloseIfDue(now)))
        {
            await notifier.NotifyAsync(photoEvent.OwnerUserId, OwnerTexts.AutoClosed(photoEvent.Name), OwnerTexts.EventLink(photoEvent.Id),
                cancellationToken);
        }

        await events.SaveChangesAsync(cancellationToken);
        foreach (var owner in due.Select(e => e.OwnerUserId).Distinct())
        {
            await cache.RemoveAsync(CacheKeys.Summary(owner), cancellationToken);
        }
    }
}

/// <summary>
/// One e-mail to the owner 24 h before the end of a collection that asked for it. The moment is computed from <c>closesAt</c>;
/// <c>EndReminderSentAt</c> is written in the same transaction as the queued e-mail, so each collection gets it at most once.
/// </summary>
public sealed record SendEndReminders : ICommand;

public sealed class SendEndRemindersHandler(IPhotoEventRepository events, IEndReminderSender sender, IOptions<PhotoDropConfiguration> options,
    TimeProvider timeProvider, ILogger<SendEndRemindersHandler> logger) : ICommandHandler<SendEndReminders>
{
    private const int BatchSize = 100;

    public async Task HandleAsync(SendEndReminders command, CancellationToken cancellationToken)
    {
        var due = await events.ListEndRemindersDueAsync(timeProvider.GetUtcNow().UtcDateTime, BatchSize, cancellationToken);
        if (due.Count == 0)
        {
            return;
        }

        if (!IsSafePublicBaseUrl(options.Value.PublicBaseUrl))
        {
            // A link in an e-mail must never point to a plain-HTTP or relative address: nothing is queued or marked, so the
            // reminders go out in the first run after the setting is fixed.
            logger.LogError("PhotoDropConfiguration.PublicBaseUrl must be an absolute HTTPS address: {Count} end reminders wait", due.Count);
            return;
        }

        foreach (var photoEvent in due)
        {
            // Checked again with the time of this very moment: the owner may have closed or moved the end meanwhile.
            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (!photoEvent.IsEndReminderDue(now))
            {
                continue;
            }

            bool queued;
            try
            {
                var panelUrl = $"{options.Value.PublicBaseUrl.TrimEnd('/')}{OwnerTexts.EventLink(photoEvent.Id)}";
                queued = await sender.QueueAsync(
                    new EndReminderMail(photoEvent.Id, photoEvent.OwnerUserId, photoEvent.Name, photoEvent.ClosesAt!.Value, panelUrl),
                    cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Identity is unreachable: nothing was queued or marked, so the next run tries again.
                logger.LogWarning(exception, "End reminder of event {EventId} (owner {UserId}) not sent, will retry", photoEvent.Id,
                    photoEvent.OwnerUserId);
                continue;
            }

            if (queued)
            {
                photoEvent.EndReminderSent(now);
            }
            else
            {
                // No owner or no verified address: retrying would never help, so the reminder is switched off.
                photoEvent.CancelEndReminder(now);
                logger.LogWarning("End reminder of event {EventId} cancelled: owner {UserId} is gone or has no verified e-mail",
                    photoEvent.Id, photoEvent.OwnerUserId);
            }

            // Saved one by one (the e-mail goes to the outbox in this save); a failing save ends the run, the next one starts clean.
            await events.SaveChangesAsync(cancellationToken);
            if (queued)
            {
                logger.LogInformation("End reminder of event {EventId} queued for owner {UserId}", photoEvent.Id, photoEvent.OwnerUserId);
            }
        }
    }

    /// <summary>Absolute, no credentials, HTTPS; plain HTTP only for a loopback host (the local stack on localhost).</summary>
    private static bool IsSafePublicBaseUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.UserInfo.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
}

/// <summary>Deletes (and by the rule revokes) tokens of events closed more than 30 minutes ago (§ 3.1, § 6.1).</summary>
public sealed record ForgetEndedTokens : ICommand;

public sealed class ForgetEndedTokensHandler(IPhotoEventRepository events, TokenRevoker revoker, TimeProvider timeProvider,
    ILogger<ForgetEndedTokensHandler> logger) : ICommandHandler<ForgetEndedTokens>
{
    public const int BatchSize = 100;

    public async Task HandleAsync(ForgetEndedTokens command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var photoEvent in await events.ListTokensToForgetAsync(now, BatchSize, cancellationToken))
        {
            if (photoEvent.Storage is not { } storage)
            {
                continue;
            }

            try
            {
                await revoker.RevokeAsync(photoEvent.OwnerUserId, storage, photoEvent.Id, null, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A token that cannot even be read (lost key) must not stop the ones behind it: it is deleted anyway, as
                // the revoker does when the cloud refuses the revoke.
                logger.LogWarning(exception, "Revoking the token of closed event {EventId} failed; it is deleted anyway", photoEvent.Id);
            }

            storage.ForgetToken();
            // Saved one by one, so a revoke that already happened is not repeated after a crash.
            await events.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Cloud token of closed event {EventId} deleted", photoEvent.Id);
        }
    }
}

/// <summary>Uploads that never finished within 24 h become expired (the cloud creates the file only when finished).</summary>
public sealed record ExpireStaleUploads : ICommand;

public sealed class ExpireStaleUploadsHandler(IPhotoEventRepository events, TimeProvider timeProvider) : ICommandHandler<ExpireStaleUploads>
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    public async Task HandleAsync(ExpireStaleUploads command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await events.ExpirePendingUploadsAsync(now - MaxAge, now, cancellationToken);
    }
}

/// <summary>Wizard connections not used within 24 h: token revoked (by the rule) and deleted.</summary>
public sealed record PurgePendingConnections : ICommand;

public sealed class PurgePendingConnectionsHandler(IPendingConnectionRepository connections, TokenRevoker revoker,
    TimeProvider timeProvider) : ICommandHandler<PurgePendingConnections>
{
    public async Task HandleAsync(PurgePendingConnections command, CancellationToken cancellationToken)
    {
        foreach (var connection in await connections.ListExpiredAsync(timeProvider.GetUtcNow().UtcDateTime, 100, cancellationToken))
        {
            await revoker.RevokeAsync(connection.OwnerUserId, connection, null, connection.Id, cancellationToken);
            connections.Remove(connection);
            await connections.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>
/// Owner notifications: "27 nowych zdjęć w »…«" at most once an hour per event, and once per connection about a lost
/// cloud or low space.
/// </summary>
public sealed record NotifyOwners : ICommand;

public sealed class NotifyOwnersHandler(IPhotoEventRepository events, IOwnerNotifier notifier, TimeProvider timeProvider)
    : ICommandHandler<NotifyOwners>
{
    public static readonly TimeSpan PhotoSummaryInterval = TimeSpan.FromHours(1);
    public const int BatchSize = 200;

    public async Task HandleAsync(NotifyOwners command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var photoEvent in await events.ListToNotifyAsync(now - PhotoSummaryInterval, BatchSize, cancellationToken))
        {
            if (photoEvent is { NotifyOwner: true, UnnotifiedUploads: > 0 }
                && (photoEvent.LastNotifiedAt is null || photoEvent.LastNotifiedAt <= now - PhotoSummaryInterval))
            {
                await notifier.NotifyAsync(photoEvent.OwnerUserId, OwnerTexts.NewPhotos(photoEvent.UnnotifiedUploads, photoEvent.Name),
                    OwnerTexts.EventLink(photoEvent.Id), cancellationToken);
                photoEvent.Notified(now);
            }
            else if (!photoEvent.NotifyOwner && photoEvent.UnnotifiedUploads > 0)
            {
                photoEvent.Notified(now);
            }

            if (photoEvent.Storage is { Status: StorageStatus.Error, ErrorNotifiedAt: null } failed)
            {
                await notifier.NotifyAsync(photoEvent.OwnerUserId, OwnerTexts.StorageLost(photoEvent.Name),
                    OwnerTexts.EventLink(photoEvent.Id), cancellationToken);
                failed.ErrorNotified(now);
            }

            if (photoEvent.Storage is { LowSpace: true, LowSpaceNotifiedAt: null, Status: StorageStatus.Active } low)
            {
                await notifier.NotifyAsync(photoEvent.OwnerUserId, OwnerTexts.LowSpace(photoEvent.Name),
                    OwnerTexts.EventLink(photoEvent.Id), cancellationToken);
                low.LowSpaceNotified(now);
            }
        }

        await events.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Daily health test of every active event's connection (§ 4.7 steps 1, 3, 5–7).</summary>
public sealed record CheckConnectionsHealth : ICommand;

public sealed class CheckConnectionsHealthHandler(IPhotoEventRepository events, ConnectionTester tester,
    ILogger<CheckConnectionsHealthHandler> logger) : ICommandHandler<CheckConnectionsHealth>
{
    public const int BatchSize = 500;

    public async Task HandleAsync(CheckConnectionsHealth command, CancellationToken cancellationToken)
    {
        // In batches by Id until none is left: a fixed first batch would leave every event past it unchecked for good.
        Guid? after = null;
        while (true)
        {
            var batch = await events.ListActiveWithStorageAsync(after, BatchSize, cancellationToken);
            foreach (var photoEvent in batch)
            {
                if (photoEvent.Storage is not { HasToken: true } storage)
                {
                    continue;
                }

                ConnectionTestResult result;
                try
                {
                    result = await tester.RunServerOnlyAsync(storage, storage.Scopes, storage.FolderId, storage.FolderName, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A token that cannot be read (lost key) must not stop the check of the events behind it.
                    logger.LogWarning(exception, "Health check of event {EventId} could not run", photoEvent.Id);
                    continue;
                }

                storage.Tested(result);
                if (!result.Ok && result.Steps.FirstOrDefault(s => s.Status == TestStepStatus.Fail) is { Code: { } code })
                {
                    storage.Failed(code);
                    logger.LogWarning("Health check of event {EventId} failed: {Code}", photoEvent.Id, code);
                }

                await events.SaveChangesAsync(cancellationToken);
            }

            if (batch.Count < BatchSize)
            {
                return;
            }

            after = batch[^1].Id;
        }
    }
}

/// <summary>Identity removed an account for good (<c>UserDeleted</c>): its tokens, events and uploads go. Idempotent.</summary>
public sealed record DeleteOwnerData(Guid UserId) : ICommand;

public sealed class DeleteOwnerDataHandler(IPhotoEventRepository events, IPendingConnectionRepository connections,
    TokenRevoker revoker) : ICommandHandler<DeleteOwnerData>
{
    public async Task HandleAsync(DeleteOwnerData command, CancellationToken cancellationToken)
    {
        var revoked = new HashSet<(StorageProviderKey, string)>();
        async Task RevokeOnceAsync(ICloudCredentials credentials)
        {
            if (credentials.EncryptedRefreshToken is not null && revoked.Add((credentials.Provider, credentials.AccountSubject)))
            {
                await revoker.RevokeAsync(command.UserId, credentials, null, null, cancellationToken, allOfOwnerGo: true);
            }
        }

        foreach (var connection in await connections.ListByOwnerAsync(command.UserId, cancellationToken))
        {
            await RevokeOnceAsync(connection);
            connections.Remove(connection);
        }

        foreach (var photoEvent in await events.ListByOwnerAsync(command.UserId, cancellationToken))
        {
            if (photoEvent.Storage is { } storage)
            {
                await RevokeOnceAsync(storage);
            }

            events.Remove(photoEvent);
        }

        await events.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>The owner's account was deactivated, deleted by themselves or brought back (Identity <c>UserAccountSuspended</c>).</summary>
public sealed record SetOwnerSuspended(Guid UserId, bool Suspended, DateTime ChangedAt) : ICommand;

public sealed class SetOwnerSuspendedHandler(IPhotoEventRepository events) : ICommandHandler<SetOwnerSuspended>
{
    public async Task HandleAsync(SetOwnerSuspended command, CancellationToken cancellationToken)
    {
        foreach (var photoEvent in await events.ListByOwnerAsync(command.UserId, cancellationToken))
        {
            photoEvent.SetOwnerSuspended(command.Suspended, command.ChangedAt);
        }

        await events.SaveChangesAsync(cancellationToken);
    }
}
