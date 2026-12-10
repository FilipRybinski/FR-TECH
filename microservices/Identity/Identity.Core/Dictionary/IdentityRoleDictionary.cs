namespace Identity.Core.Dictionary;

/// <summary>
/// Roles of an account, one per account, written into the session token. Decision D1 (HANDOFF 2026-12-06): only these two
/// for now; the former <c>Moderator</c> was removed (migration <c>AdminPanel</c> moved its accounts to <see cref="User"/>).
/// </summary>
public static class UserRoleDictionary
{
    public const string User = "User";
    public const string Administrator = "Administrator";

    public static readonly IReadOnlyList<string> All = [User, Administrator];

    /// <summary>The stored name for a role given by a client (case-insensitive), or null for an unknown role.</summary>
    public static string? Parse(string? value) =>
        All.FirstOrDefault(role => string.Equals(role, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}
