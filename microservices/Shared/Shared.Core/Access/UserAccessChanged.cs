namespace Shared.Core.Access;

/// <summary>
/// Published by Identity whenever what a user's session token says stops being true (role or module access changed,
/// account blocked, unblocked or deleted). Every service that accepts session tokens keeps the newest
/// <see cref="AccessStamp"/> per user and rejects tokens that carry an older one, so the change applies at once
/// everywhere instead of when the token expires (decision D2, HANDOFF 2026-12-06).
/// </summary>
/// <param name="AccessStamp">The user's new stamp; tokens issued after the change carry it in <see cref="AccessClaims.AccessStamp"/>.</param>
/// <param name="ChangedAt">UTC time of the change; after the token lifetime has passed, no token older than the change is valid anyway.</param>
public sealed record UserAccessChanged(Guid UserId, Guid AccessStamp, DateTime ChangedAt);

/// <summary>Claims Identity writes into the session token.</summary>
public static class AccessClaims
{
    /// <summary>The user's access stamp at the time the token was issued.</summary>
    public const string AccessStamp = "access_stamp";

    /// <summary>
    /// One claim per module the user may not open (<c>deniedModules</c>, docs/ARCHITECTURE.md § 6). Module APIs check it without
    /// calling Identity; a change renews the access stamp, so a token with an outdated list is refused (decision D2).
    /// </summary>
    public const string DeniedModule = "denied_module";
}
