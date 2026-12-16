using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>Requests to switch two-step verification off after a delay, and their links (D1).</summary>
public interface ITwoFactorDisableRepository
{
    /// <summary>The pending request of the account (tracked), or null.</summary>
    Task<TwoFactorDisableRequest?> GetPendingAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Same, read-only: for the banner and for the checks that change nothing.</summary>
    Task<TwoFactorDisableRequest?> PeekPendingAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>A request by id (tracked).</summary>
    Task<TwoFactorDisableRequest?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(TwoFactorDisableRequest request);

    void Add(TwoFactorDisableLink link);

    /// <summary>When the account's latest request was cancelled; null when none was.</summary>
    Task<DateTime?> LastCancelledAtAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Creation times of the requests the account made since <paramref name="since"/>, oldest first.</summary>
    Task<IReadOnlyList<DateTime>> CreatedSinceAsync(Guid userId, DateTime since, CancellationToken cancellationToken);

    /// <summary>When the latest mailbox-proof link of the account was made; null when none was.</summary>
    Task<DateTime?> LastProofLinkAtAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>A link by the hash of its secret (read-only).</summary>
    Task<TwoFactorDisableLink?> PeekLinkByHashAsync(byte[] secretHash, CancellationToken cancellationToken);

    /// <summary>A link by id (tracked).</summary>
    Task<TwoFactorDisableLink?> GetLinkAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels the pending request of the account with a single statement; true when there was one. Usable inside any
    /// transaction (a sign-in, a reset, a lock held by an administrator).
    /// </summary>
    Task<bool> CancelPendingAsync(Guid userId, string reason, DateTime now, CancellationToken cancellationToken);

    /// <summary>Accounts with a request that is due or has a reminder due at <paramref name="now"/>, oldest first.</summary>
    Task<IReadOnlyList<Guid>> GetDueUserIdsAsync(DateTime now, int take, CancellationToken cancellationToken);

    /// <summary>Deletes links that ended before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleLinksAsync(DateTime before, CancellationToken cancellationToken);
}
