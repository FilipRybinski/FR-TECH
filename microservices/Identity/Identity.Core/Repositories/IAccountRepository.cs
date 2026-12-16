using Identity.Core.DTO;
using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>The user's own account settings (docs/ARCHITECTURE.md § 3.2).</summary>
public interface IAccountRepository
{
    /// <summary>Settings view of a live (not deleted) account, or null.</summary>
    Task<AccountDto?> GetAccountAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Like <see cref="GetAccountAsync"/>, but null also when the access stamp is not <paramref name="accessStamp"/> (no lock).</summary>
    Task<AccountDto?> GetAccountByStampAsync(Guid id, Guid accessStamp, CancellationToken cancellationToken);

    /// <summary>
    /// Tracked account with its role, preferences, denied modules and recovery codes (enough for <c>IdentityDto</c>), or
    /// null when it does not exist or is deleted (with <paramref name="includeDeletedBySelf"/>: deleted by the user
    /// themselves is returned too, D-U8). Save with <c>IUnitOfWork</c>.
    /// </summary>
    Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken, bool includeDeletedBySelf = false);

    /// <summary>
    /// Like <see cref="GetForUpdateAsync"/> for a live account, but first locks the database row (<c>FOR UPDATE</c>, until the
    /// end of the transaction) and only while its access stamp is <paramref name="accessStamp"/>; null when the stamp has
    /// changed, the account is gone or deleted. Call it inside a transaction.
    /// </summary>
    Task<_Identity?> GetForUpdateByStampAsync(Guid id, Guid accessStamp, CancellationToken cancellationToken);

    /// <summary>The live account without tracking or a lock (role and preferences loaded), or null; for checks done outside a transaction.</summary>
    Task<_Identity?> GetUntrackedAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the row of a live account by id (<c>FOR UPDATE</c>, until the end of the transaction) and returns it tracked, like
    /// <see cref="GetForUpdateAsync"/>; null when it does not exist or is deleted. Call it inside a transaction.
    /// </summary>
    Task<_Identity?> GetForUpdateLockedAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Locks the row of an address (<c>FOR UPDATE</c>, until the end of the transaction) and returns the tracked account,
    /// deleted and blocked ones too; null when the address has no account. <paramref name="email"/> must be normalized.
    /// Call it inside a transaction.
    /// </summary>
    Task<_Identity?> GetForClaimAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Untracked account for a sign-in by e-mail, including one the user deleted themselves (signing in restores it).
    /// <paramref name="email"/> must be normalized. One statement for an existing and for an unknown address: the denied
    /// modules are NOT loaded (<c>DeniedModules</c> is empty here, not "nothing denied"); the session start reads them with the
    /// account it saves (<c>SignInFlow.StartAsync</c>).
    /// </summary>
    Task<_Identity?> GetForSignInAsync(string email, CancellationToken cancellationToken);

    /// <summary>Whether another account (deleted ones included) uses the address. <paramref name="email"/> must be normalized.</summary>
    Task<bool> IsEmailTakenAsync(string email, Guid exceptUserId, CancellationToken cancellationToken);
}
