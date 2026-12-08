using Identity.Core.DTO;
using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>The user's own account settings (docs/archive/ACCOUNT-SETTINGS.md).</summary>
public interface IAccountRepository
{
    /// <summary>Settings view of a live (not deleted) account, or null.</summary>
    Task<AccountDto?> GetAccountAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Tracked account with its role, preferences, denied modules and recovery codes (enough for <c>IdentityDto</c>), or
    /// null when it does not exist or is deleted (with <paramref name="includeDeletedBySelf"/>: deleted by the user
    /// themselves is returned too, D-U8). Save with <c>IUnitOfWork</c>.
    /// </summary>
    Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken, bool includeDeletedBySelf = false);

    /// <summary>
    /// Untracked account for a sign-in by e-mail, including one the user deleted themselves (signing in restores it).
    /// <paramref name="email"/> must be normalized.
    /// </summary>
    Task<_Identity?> GetForSignInAsync(string email, CancellationToken cancellationToken);

    /// <summary>Whether another account (deleted ones included) uses the address. <paramref name="email"/> must be normalized.</summary>
    Task<bool> IsEmailTakenAsync(string email, Guid exceptUserId, CancellationToken cancellationToken);
}
