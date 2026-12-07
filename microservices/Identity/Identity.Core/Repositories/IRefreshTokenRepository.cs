using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Saves a new token at once.</summary>
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the token as replaced by <paramref name="replacement"/> and saves the replacement, atomically; false when
    /// another request replaced or revoked it first (nothing is saved then).
    /// </summary>
    Task<bool> TryReplaceAsync(Guid tokenId, RefreshToken replacement, DateTime now, CancellationToken cancellationToken);

    Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Ends every session of the user (password reset, block, deletion).</summary>
    Task RevokeAllForUserAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Deletes tokens that stopped working before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
