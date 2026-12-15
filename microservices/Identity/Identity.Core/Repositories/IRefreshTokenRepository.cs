using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>What <see cref="IRefreshTokenRepository.TryReplaceAsync"/> did.</summary>
public enum RefreshReplacement
{
    Replaced,

    /// <summary>Another request replaced or revoked the token first.</summary>
    Lost,

    /// <summary>The account changed after the renewal read it (its access stamp is not the one given).</summary>
    AccountChanged,
}

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Saves a new token at once.</summary>
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the token as replaced by <paramref name="replacement"/> and saves the replacement, atomically. The first
    /// statement of the transaction locks the account row (FOR SHARE) and checks it still has
    /// <paramref name="accessStamp"/>, the state the renewal read: a change that is committing waits for the transaction
    /// (and then revokes the new token too), one that committed first refuses the renewal. Nothing is saved unless the
    /// result is <see cref="RefreshReplacement.Replaced"/>.
    /// </summary>
    Task<RefreshReplacement> TryReplaceAsync(Guid tokenId, RefreshToken replacement, Guid accessStamp, DateTime now,
        CancellationToken cancellationToken);

    /// <summary>Confirms a concurrent renewal left a live token family for the account state used to issue the JWT.</summary>
    Task<bool> CanRenewDuringGraceAsync(Guid tokenId, Guid userId, Guid accessStamp, DateTime now, TimeSpan grace,
        CancellationToken cancellationToken);

    Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Ends every session of the user (password reset, block, deletion).</summary>
    Task RevokeAllForUserAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Deletes tokens that stopped working before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
