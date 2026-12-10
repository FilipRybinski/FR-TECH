namespace Identity.Application.Admin;

// Request bodies of the admin API (/Identity/admin/users). The administrator's id comes from the session cookie.

/// <param name="Role"><c>User</c> or <c>Administrator</c>.</param>
public sealed record ChangeRoleRequest(string Role);

/// <param name="DeniedModules">The full list of modules the user may not open (known keys only: <c>dashboard</c>).</param>
public sealed record SetModulesRequest(IReadOnlyList<string> DeniedModules);

/// <param name="Until">End of the block (UTC, in the future); null = indefinitely.</param>
/// <param name="Reason">At most 500 characters.</param>
/// <param name="ShowReason">Show the reason to the user on the sign-in screen and in the e-mail.</param>
public sealed record BlockUserRequest(DateTime? Until, string? Reason, bool ShowReason);

/// <param name="Action">confirm-email | block | unblock | delete | restore</param>
/// <param name="Ids">1–100 accounts.</param>
/// <param name="Block">Required for <c>block</c>.</param>
public sealed record BulkUserRequest(string Action, IReadOnlyList<Guid> Ids, BlockUserRequest? Block);

/// <summary>Internal batch lookup (Notification: recipients of an admin message).</summary>
public sealed record InternalUsersRequest(IReadOnlyList<Guid> Ids);

public static class BulkActions
{
    public const string ConfirmEmail = "confirm-email";
    public const string Block = "block";
    public const string Unblock = "unblock";
    public const string Delete = "delete";
    public const string Restore = "restore";

    public static readonly IReadOnlyList<string> All = [ConfirmEmail, Block, Unblock, Delete, Restore];
}
