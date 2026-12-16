namespace Identity.Core.Entities;

/// <summary>
/// One entry of a user's change history ("Historia zmian"), written with the change. The actor's address is copied, so the
/// history still reads well after the administrator's account is gone. Removed together with the account.
/// </summary>
public sealed class AdminAuditEntry
{
    public const int ActionMaxLength = 40;
    public const int ActorEmailMaxLength = _Identity.EmailMaxLength;

    private AdminAuditEntry()
    {
    }

    /// <param name="detailsJson">Action-specific values as JSON (e.g. <c>{"from":"User","to":"Administrator"}</c>), or null.</param>
    public AdminAuditEntry(Guid targetUserId, Guid? actorId, string? actorEmail, string action, string? detailsJson, DateTime at)
    {
        Id = Guid.CreateVersion7();
        TargetUserId = targetUserId;
        ActorId = actorId;
        ActorEmail = actorEmail;
        Action = action;
        DetailsJson = detailsJson;
        At = at;
    }

    public Guid Id { get; private set; }
    public Guid TargetUserId { get; private set; }

    /// <summary>The administrator; null when the user or the system did it.</summary>
    public Guid? ActorId { get; private set; }

    public string? ActorEmail { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string? DetailsJson { get; private set; }
    public DateTime At { get; private set; }
}

/// <summary>Values of <see cref="AdminAuditEntry.Action"/>, as the frontend shows them.</summary>
public static class AuditActions
{
    public const string AccountCreated = "account-created";
    public const string EmailConfirmed = "email-confirmed";
    public const string EmailConfirmedByAdmin = "email-confirmed-by-admin";
    public const string ConfirmationResent = "confirmation-resent";
    public const string RoleChanged = "role-changed";
    public const string ModulesChanged = "modules-changed";
    public const string Blocked = "blocked";
    public const string Unblocked = "unblocked";

    /// <summary>A timed block ran out and the background job lifted it (no actor, no e-mail).</summary>
    public const string BlockExpired = "block-expired";
    public const string Deleted = "deleted";
    public const string Restored = "restored";

    /// <summary>An administrator turned off two-step verification (lost phone, docs/ARCHITECTURE.md § 3.2 D-U5).</summary>
    public const string TwoFactorDisabled = "two-factor-disabled";
}
