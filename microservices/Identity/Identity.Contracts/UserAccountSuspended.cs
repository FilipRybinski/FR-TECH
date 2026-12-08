namespace Identity.Contracts;

/// <summary>
/// Published by Identity when a user deactivates or deletes their own account (<paramref name="Suspended"/> true) and when
/// signing in brings it back (false), docs/archive/ACCOUNT-SETTINGS.md D-U8. Services hide what the user shares with others (e.g.
/// guest pages of photo collections) while it is suspended. Consumers keep the newest <paramref name="ChangedAt"/>.
/// </summary>
public sealed record UserAccountSuspended(Guid UserId, bool Suspended, DateTime ChangedAt);
