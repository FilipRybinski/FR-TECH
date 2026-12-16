namespace PhotoDrop.Application.Abstractions;

/// <summary>AES-256-GCM for refresh tokens and other secrets kept by the server (§ 6.1). Keys come from configuration, never from the database.</summary>
public interface ITokenProtector
{
    /// <summary>Encrypts with the current key; returns the ciphertext and the id of the key used.</summary>
    (byte[] Ciphertext, string KeyId) Protect(string plaintext);

    string Unprotect(byte[] ciphertext, string keyId);
}

/// <summary>
/// Short-lived server state (§ 4.1): OAuth state, test state, upload session state, access tokens, summary cache and
/// rate-limit counters. Redis in production, memory for one local instance.
/// </summary>
public interface IPhotoDropCache
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken);
    Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken);
    Task RemoveAsync(string key, CancellationToken cancellationToken);

    /// <summary>Reads and deletes in one step (one-time OAuth state).</summary>
    Task<string?> TakeAsync(string key, CancellationToken cancellationToken);

    /// <summary>Increments a counter that expires <paramref name="window"/> after its first hit; returns the new value and the time left.</summary>
    Task<(long Count, TimeSpan TimeLeft)> IncrementAsync(string key, TimeSpan window, CancellationToken cancellationToken);

    /// <summary>Current value of a counter (0 when absent) and the time left of its window.</summary>
    Task<(long Count, TimeSpan TimeLeft)> PeekAsync(string key, CancellationToken cancellationToken);
}

/// <summary>
/// A notification to the owner: a key and parameters that Notification writes in the language of the owner's account, and the Polish
/// <paramref name="Title"/> and <paramref name="Text"/> as the fallback for a receiver that does not know the key (an older one).
/// </summary>
public sealed record OwnerMessage(string Key, IReadOnlyDictionary<string, string> Parameters, string Title, string Text);

/// <summary>Personal notifications in the bell (Notification <c>SendUserNotification</c> through the outbox).</summary>
public interface IOwnerNotifier
{
    /// <summary>Queued with the next <c>SaveChangesAsync</c> of the repositories, so it goes out exactly when the change is saved.</summary>
    Task NotifyAsync(Guid ownerUserId, OwnerMessage message, string? link, CancellationToken cancellationToken);
}

/// <summary>What the owner gets in the reminder e-mail before the end of a collection.</summary>
public sealed record EndReminderMail(Guid EventId, Guid OwnerUserId, string CollectionName, DateTime ClosesAtUtc, string PanelUrl);

/// <summary>Sends the e-mail reminder before the end of a collection (Mailer through the outbox; the address comes from Identity).</summary>
public interface IEndReminderSender
{
    /// <summary>
    /// Queues the e-mail with the next <c>SaveChangesAsync</c> of the repositories, so it goes out exactly when the change is saved.
    /// False when the owner is gone or has no verified address (nothing is queued). A temporary failure of Identity throws.
    /// </summary>
    Task<bool> QueueAsync(EndReminderMail mail, CancellationToken cancellationToken);
}

/// <summary>Runs a background job on one instance only (Postgres advisory lock).</summary>
public interface ISingleInstanceLock
{
    /// <summary>Runs <paramref name="work"/> when this instance holds the lock named <paramref name="name"/>; false when another one does.</summary>
    Task<bool> RunExclusiveAsync(string name, Func<CancellationToken, Task> work, CancellationToken cancellationToken);
}
