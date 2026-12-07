namespace Identity.Core.Admin;

/// <summary>Status of an account in the admin panel. Blocked wins over pending; deleted accounts are only in their own tab.</summary>
public enum AdminUserStatus
{
    Active,
    Pending,
    Blocked,
    Deleted,
}

public static class AdminUserStatusValues
{
    public static string ToValue(AdminUserStatus status) => status switch
    {
        AdminUserStatus.Active => "active",
        AdminUserStatus.Pending => "pending",
        AdminUserStatus.Blocked => "blocked",
        AdminUserStatus.Deleted => "deleted",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static AdminUserStatus? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "active" => AdminUserStatus.Active,
        "pending" => AdminUserStatus.Pending,
        "blocked" => AdminUserStatus.Blocked,
        "deleted" => AdminUserStatus.Deleted,
        _ => null,
    };
}
