namespace Identity.Core.Entities;

public class _Identity
{
    /// <param name="termsVersion">Version of the terms and privacy policy the user accepted when signing up.</param>
    public _Identity(string email, string password, string name, string surname, Guid roleId, string termsVersion)
    {
        // Version 7 GUIDs are time-ordered: new rows land at the end of the primary key index
        // instead of at random pages, and the id is known before the row is saved.
        Id = Guid.CreateVersion7();
        Email = NormalizeEmail(email);
        Password = password;
        Name = name.Trim();
        Surname = surname.Trim();
        RoleId = roleId;
        CreatedAt = DateTime.UtcNow;
        TermsAcceptedAt = CreatedAt;
        TermsVersion = termsVersion;
        AccessStamp = Guid.NewGuid();
    }

    public Guid Id { get; private set; }
    public string Email { get; private set; }
    public string? GoogleSubject { get; private set; }

    public void SetGoogleSubject(string subject) => GoogleSubject = subject;
    public string Password { get; private set; }
    public string Name { get; private set; }
    public string Surname { get; private set; }
    public Guid RoleId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>When the user accepted the terms and privacy policy (UTC); null for accounts from before consent was recorded.</summary>
    public DateTime? TermsAcceptedAt { get; private set; }

    /// <summary>Version of the accepted terms (<see cref="Configuration.TermsConfiguration.CurrentVersion"/> at sign-up).</summary>
    public string? TermsVersion { get; private set; }

    /// <summary>When the user confirmed the e-mail address; null until then. Unconfirmed accounts cannot sign in.</summary>
    public DateTime? EmailConfirmedAt { get; private set; }

    public bool IsEmailConfirmed => EmailConfirmedAt is not null;

    public virtual Role Role { get; private set; }

    public const int BlockReasonMaxLength = 500;

    /// <summary>
    /// Changes whenever the session token stops telling the truth (role, modules, block, deletion). Written into the token;
    /// services refuse tokens with an older stamp (decision D2), and <c>IsAuthorized</c> issues a new one.
    /// </summary>
    public Guid AccessStamp { get; private set; }

    /// <summary>When <see cref="AccessStamp"/> last changed; null when it never did.</summary>
    public DateTime? AccessChangedAt { get; private set; }

    /// <summary>Set while a block exists (it may have expired: see <see cref="IsBlockedAt"/>).</summary>
    public DateTime? BlockedAt { get; private set; }

    /// <summary>End of the block; null with <see cref="BlockedAt"/> set = indefinitely. An expired block needs no clean-up.</summary>
    public DateTime? BlockedUntil { get; private set; }

    public string? BlockReason { get; private set; }

    /// <summary>Whether the user sees <see cref="BlockReason"/> when signing in.</summary>
    public bool ShowBlockReason { get; private set; }

    public Guid? BlockedById { get; private set; }
    public DateTime? LastSignInAt { get; private set; }
    public DateTime? LastSeenAt { get; private set; }

    /// <summary>Soft deletion (decision D3): hidden everywhere but the admin panel, removed for good after the retention.</summary>
    public DateTime? DeletedAt { get; private set; }

    public Guid? DeletedById { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    public virtual ICollection<UserDeniedModule> DeniedModules { get; private set; } = new List<UserDeniedModule>();

    public bool IsBlockedAt(DateTime now) => BlockedAt is not null && (BlockedUntil is null || BlockedUntil > now);

    public bool IsAdministrator => Role?.Name == Dictionary.UserRoleDictionary.Administrator;

    /// <summary>Counts as an administrator who can still act: not blocked and not deleted.</summary>
    public bool IsActiveAdministratorAt(DateTime now) => IsAdministrator && !IsBlockedAt(now) && !IsDeleted;

    public void ChangeRole(Role role, DateTime now)
    {
        Role = role;
        RoleId = role.Id;
        RenewAccessStamp(now);
    }

    /// <summary>Replaces the denied modules; keys must be known (validated by the caller).</summary>
    public void SetDeniedModules(IReadOnlyCollection<string> modules, DateTime now)
    {
        var wanted = modules.Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        foreach (var removed in DeniedModules.Where(m => !wanted.Contains(m.Module)).ToList())
        {
            DeniedModules.Remove(removed);
        }

        foreach (var added in wanted.Where(m => DeniedModules.All(d => d.Module != m)))
        {
            DeniedModules.Add(new UserDeniedModule(Id, added));
        }

        RenewAccessStamp(now);
    }

    /// <param name="until">End of the block, in the future; null = indefinitely.</param>
    public void Block(DateTime? until, string? reason, bool showReason, Guid blockedBy, DateTime now)
    {
        if (until is { } end && end <= now)
        {
            throw new ArgumentException("A block must end in the future.", nameof(until));
        }

        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        BlockedAt = now;
        BlockedUntil = until;
        BlockReason = trimmed;
        ShowBlockReason = showReason && trimmed is not null;
        BlockedById = blockedBy;
        RenewAccessStamp(now);
    }

    public void Unblock(DateTime now)
    {
        BlockedAt = null;
        BlockedUntil = null;
        BlockReason = null;
        ShowBlockReason = false;
        BlockedById = null;
        RenewAccessStamp(now);
    }

    public void MarkDeleted(Guid deletedBy, DateTime now)
    {
        DeletedAt = now;
        DeletedById = deletedBy;
        RenewAccessStamp(now);
    }

    public void Restore()
    {
        DeletedAt = null;
        DeletedById = null;
    }

    /// <summary>Confirms the address by hand (administrator); keeps the first confirmation time.</summary>
    public void ConfirmEmail(DateTime now) => EmailConfirmedAt ??= now;

    private void RenewAccessStamp(DateTime now)
    {
        AccessStamp = Guid.NewGuid();
        AccessChangedAt = now;
    }

    /// <summary>Preferences in their own table (1–1). Loaded only where needed; set for a new user by <see cref="SetPreferences"/>.</summary>
    public virtual UserPreferences? Preferences { get; private set; }

    /// <summary>Attaches the preferences of a new user, so both rows are inserted in one transaction.</summary>
    public void SetPreferences(UserPreferences preferences)
    {
        if (preferences.UserId != Id)
        {
            throw new ArgumentException("Preferences belong to another user.", nameof(preferences));
        }

        Preferences = preferences;
    }

    /// <summary>
    /// E-mail addresses are compared case-insensitively: they are stored trimmed and in lower case,
    /// so a plain unique index enforces uniqueness and serves lookups.
    /// </summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
