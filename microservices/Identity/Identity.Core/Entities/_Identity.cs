namespace Identity.Core.Entities;

public class _Identity
{
    /// <summary>For EF Core: the public constructor takes the clock value <c>now</c>, which is not a mapped property.</summary>
    private _Identity()
    {
        Email = string.Empty;
        Password = string.Empty;
    }

    /// <param name="termsVersion">Version of the terms and privacy policy the user accepted when signing up.</param>
    /// <param name="now">Current UTC time from the caller's clock: creation and terms acceptance.</param>
    public _Identity(string email, string password, Guid roleId, string termsVersion, DateTime now)
    {
        // Version 7 GUIDs are time-ordered: new rows land at the end of the primary key index
        // instead of at random pages, and the id is known before the row is saved.
        Id = Guid.CreateVersion7();
        Email = NormalizeEmail(email);
        Password = password;
        RoleId = roleId;
        CreatedAt = now;
        TermsAcceptedAt = CreatedAt;
        TermsVersion = termsVersion;
        AccessStamp = Guid.NewGuid();
        HasPassword = true;
    }

    public Guid Id { get; private set; }
    public string Email { get; private set; }
    public string? GoogleSubject { get; private set; }

    public void SetGoogleSubject(string subject) => GoogleSubject = subject;

    /// <summary>Address of the connected Google account, shown in the settings (D-U6); null when unknown or not connected.</summary>
    public string? GoogleEmail { get; private set; }

    /// <summary>When Google was connected (D1, "To nie ja" disconnects a recent link); null for links made before it was recorded.</summary>
    public DateTime? GoogleLinkedAt { get; private set; }

    public const int EmailMaxLength = 254;

    /// <summary>
    /// The user knows a password (docs/ARCHITECTURE.md § 3.2 D-U1). Accounts created with Google get a random one they do
    /// not know: false until they set one with the e-mailed link. Drives the UI and the actions that ask for the password.
    /// </summary>
    public bool HasPassword { get; private set; }

    public DateTime? PasswordChangedAt { get; private set; }

    /// <summary>New address waiting for confirmation from its mailbox (D-U3); the account keeps <see cref="Email"/> until then.</summary>
    public string? PendingEmail { get; private set; }

    public DateTime? PendingEmailRequestedAt { get; private set; }

    /// <summary>The TOTP secret, encrypted with Data Protection (D-U5); null when two-step verification is off.</summary>
    public string? TwoFactorSecret { get; private set; }

    public DateTime? TwoFactorEnabledAt { get; private set; }

    public bool IsTwoFactorEnabled => TwoFactorEnabledAt is not null && TwoFactorSecret is not null;

    /// <summary>Last accepted TOTP time step: a code is accepted once (RFC 6238 § 5.2).</summary>
    public long? TwoFactorLastStep { get; private set; }

    /// <summary>Secret of a setup in progress (wizard), encrypted; becomes <see cref="TwoFactorSecret"/> after a correct code.</summary>
    public string? TwoFactorPendingSecret { get; private set; }

    public DateTime? TwoFactorPendingAt { get; private set; }

    public virtual ICollection<TwoFactorRecoveryCode> RecoveryCodes { get; private set; } = new List<TwoFactorRecoveryCode>();

    /// <summary>Turned off by the user (D-U8): no sign-in until they reactivate it, no notifications.</summary>
    public DateTime? DeactivatedAt { get; private set; }

    public bool IsDeactivated => DeactivatedAt is not null;

    /// <summary>Deleted by the user (not by an administrator): signing in within the retention restores it.</summary>
    public bool IsDeletedBySelf => DeletedAt is not null && DeletedById == Id;
    public string Password { get; private set; }
    public Guid RoleId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>When the user accepted the terms and privacy policy (UTC); null for accounts from before consent was recorded.</summary>
    public DateTime? TermsAcceptedAt { get; private set; }

    /// <summary>Version of the accepted terms (<see cref="Configuration.TermsConfiguration.CurrentVersion"/> at sign-up).</summary>
    public string? TermsVersion { get; private set; }

    /// <summary>When the user confirmed the e-mail address; null until then. Unconfirmed accounts cannot sign in.</summary>
    public DateTime? EmailConfirmedAt { get; private set; }

    public bool IsEmailConfirmed => EmailConfirmedAt is not null;

    public virtual Role Role { get; private set; } = null!;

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
    public bool IsActiveAdministratorAt(DateTime now) => IsAdministrator && !IsBlockedAt(now) && !IsDeleted && !IsDeactivated;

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

    /// <summary>
    /// The mailbox of an unconfirmed account was proven by a sign-up code or link (plan §4.2): whoever created the row with
    /// this address no longer has any claim on it. Only the sign-up from the mailbox calls this. Takes the new password (or
    /// a random one nobody knows: <paramref name="knowsPassword"/> false), confirms the address, records the new consent and
    /// renews the stamp. Id, role and denied modules stay. The caller ends sessions and forgets sign-in codes.
    /// </summary>
    public void ClaimByMailbox(string securedPassword, bool knowsPassword, string termsVersion, DateTime now)
    {
        if (IsEmailConfirmed)
        {
            throw new InvalidOperationException("A confirmed account is never claimed.");
        }

        Password = securedPassword;
        HasPassword = knowsPassword;
        PasswordChangedAt = knowsPassword ? now : null;
        EmailConfirmedAt = now;
        TermsAcceptedAt = now;
        TermsVersion = termsVersion;
        PendingEmail = null;
        PendingEmailRequestedAt = null;
        RenewAccessStamp(now);
    }

    /// <summary>
    /// An administrator confirmed the address by hand: the person who typed it never proved the mailbox, so the password they
    /// chose is replaced with a random one nobody knows and the stamp is renewed. The caller ends sessions and forgets
    /// sign-in codes. A confirmed account is not touched.
    /// </summary>
    public bool ConfirmByAdmin(string randomSecuredPassword, DateTime now)
    {
        if (IsEmailConfirmed)
        {
            return false;
        }

        Password = randomSecuredPassword;
        HasPassword = false;
        PasswordChangedAt = null;
        EmailConfirmedAt = now;
        RenewAccessStamp(now);
        return true;
    }

    /// <summary>Connects a Google account (D-U6).</summary>
    public void LinkGoogle(string subject, string? email, DateTime? now = null)
    {
        GoogleSubject = subject;
        GoogleEmail = email;
        GoogleLinkedAt = now;
    }

    public void UnlinkGoogle(DateTime now)
    {
        GoogleSubject = null;
        GoogleEmail = null;
        GoogleLinkedAt = null;
        RenewAccessStamp(now);
    }

    /// <summary>
    /// A new password (change, reset or the "set password" link). Ends every token issued before: the caller revokes
    /// the other sessions and issues the current one a new token.
    /// </summary>
    public void SetPassword(string securedPassword, DateTime now)
    {
        Password = securedPassword;
        HasPassword = true;
        PasswordChangedAt = now;
        RenewAccessStamp(now);
    }

    /// <summary>A correct password sign-in proves the user knows it (D-U1, accounts linked to Google before the flag existed).</summary>
    public void MarkPasswordKnown() => HasPassword = true;

    /// <summary>A new account created with Google gets a random password nobody knows (D-U1).</summary>
    public void MarkPasswordUnknown() => HasPassword = false;

    public void RequestEmailChange(string newEmail, DateTime now)
    {
        PendingEmail = NormalizeEmail(newEmail);
        PendingEmailRequestedAt = now;
    }

    public void CancelEmailChange()
    {
        PendingEmail = null;
        PendingEmailRequestedAt = null;
    }

    /// <summary>The new address is confirmed from its mailbox: it becomes the e-mail, every session ends (D-U3).</summary>
    public void ConfirmEmailChange(DateTime now)
    {
        if (PendingEmail is null)
        {
            throw new InvalidOperationException("No e-mail change is pending.");
        }

        Email = PendingEmail;
        EmailConfirmedAt ??= now;
        CancelEmailChange();
        RenewAccessStamp(now);
    }

    public void StartTwoFactorSetup(string protectedSecret, DateTime now)
    {
        TwoFactorPendingSecret = protectedSecret;
        TwoFactorPendingAt = now;
    }

    /// <summary>Turns two-step verification on with the secret of the setup and new recovery code hashes.</summary>
    public void EnableTwoFactor(long acceptedStep, IEnumerable<string> recoveryCodeHashes, DateTime now)
    {
        TwoFactorSecret = TwoFactorPendingSecret ?? throw new InvalidOperationException("No setup in progress.");
        TwoFactorEnabledAt = now;
        TwoFactorLastStep = acceptedStep;
        TwoFactorPendingSecret = null;
        TwoFactorPendingAt = null;
        ReplaceRecoveryCodes(recoveryCodeHashes);
    }

    public void DisableTwoFactor()
    {
        TwoFactorSecret = null;
        TwoFactorEnabledAt = null;
        TwoFactorLastStep = null;
        TwoFactorPendingSecret = null;
        TwoFactorPendingAt = null;
        RecoveryCodes.Clear();
    }

    public void ReplaceRecoveryCodes(IEnumerable<string> hashes)
    {
        RecoveryCodes.Clear();
        foreach (var hash in hashes)
        {
            RecoveryCodes.Add(new TwoFactorRecoveryCode(Id, hash));
        }
    }

    /// <summary>Remembers the accepted TOTP step, so the same code is not accepted again.</summary>
    public void AcceptTwoFactorStep(long step) => TwoFactorLastStep = step;

    public void Deactivate(DateTime now)
    {
        DeactivatedAt = now;
        RenewAccessStamp(now);
    }

    /// <summary>Undoes a deactivation or a deletion by the user (D-U8); not one by an administrator.</summary>
    public void Reactivate(DateTime now)
    {
        DeactivatedAt = null;
        if (IsDeletedBySelf)
        {
            Restore();
        }

        RenewAccessStamp(now);
    }

    public void DeleteBySelf(DateTime now) => MarkDeleted(Id, now);

    /// <summary>A device was signed out (D-U7): every token issued before is stale; devices still signed in renew theirs.</summary>
    public void RenewSessions(DateTime now) => RenewAccessStamp(now);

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
