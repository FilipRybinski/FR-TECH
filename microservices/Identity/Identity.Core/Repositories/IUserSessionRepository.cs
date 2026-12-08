using Identity.Core.Entities;

namespace Identity.Core.Repositories;

/// <summary>Sign-ins shown in the settings (D-U7); revoking one revokes its refresh tokens too.</summary>
public interface IUserSessionRepository
{
    /// <summary>Saves a new session with its first refresh token, at once.</summary>
    Task StartAsync(UserSession session, RefreshToken token, CancellationToken cancellationToken);

    /// <summary>Sessions that still work, newest activity first.</summary>
    Task<IReadOnlyList<UserSession>> GetActiveAsync(Guid userId, DateTime now, CancellationToken cancellationToken);

    Task<bool> IsActiveAsync(Guid sessionId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Writes "last seen" unless it was written less than <paramref name="resolution"/> ago.</summary>
    Task TouchAsync(Guid sessionId, DateTime now, TimeSpan resolution, CancellationToken cancellationToken);

    /// <summary>Ends one session of the user; false when it is not theirs or already ended.</summary>
    Task<bool> RevokeAsync(Guid userId, Guid sessionId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Ends every session of the user except <paramref name="keepSessionId"/> (null = all); returns how many.</summary>
    Task<int> RevokeAllAsync(Guid userId, Guid? keepSessionId, DateTime now, CancellationToken cancellationToken);

    /// <summary>Deletes sessions (and their tokens) that ended before <paramref name="before"/>.</summary>
    Task<int> DeleteEndedAsync(DateTime before, CancellationToken cancellationToken);
}
