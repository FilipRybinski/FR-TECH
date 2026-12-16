namespace Identity.Core.Entities;

public enum TwoFactorDisableMode
{
    /// <summary>Password and a browser trusted for the account: the short delay.</summary>
    Trusted = 1,

    /// <summary>Anything else, including an account without a password: the long delay.</summary>
    Untrusted = 2,
}

public enum TwoFactorDisableState
{
    Pending = 1,
    Cancelled = 2,
    Executed = 3,
}

/// <summary>
/// A request to switch two-step verification off after a delay (D1). The deadline is computed by the server when the request
/// is made and never changes. At most one request per account is pending (partial unique index). The reminder times are
/// computed at creation, so a later change of the configuration does not move them.
/// </summary>
public sealed class TwoFactorDisableRequest
{
    public const int CancelReasonMaxLength = 32;

    private TwoFactorDisableRequest()
    {
    }

    public TwoFactorDisableRequest(Guid userId, TwoFactorDisableMode mode, TimeSpan delay, DateTime now)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        Mode = mode;
        State = TwoFactorDisableState.Pending;
        CreatedAt = now;
        DeadlineAt = now + delay;
        HalfReminderAt = now + delay / 2;
        FinalReminderAt = DeadlineAt - TimeSpan.FromHours(24);
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public TwoFactorDisableMode Mode { get; private set; }
    public TwoFactorDisableState State { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime DeadlineAt { get; private set; }
    public DateTime HalfReminderAt { get; private set; }
    public DateTime FinalReminderAt { get; private set; }
    public DateTime? HalfReminderSentAt { get; private set; }
    public DateTime? FinalReminderSentAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTime? ExecutedAt { get; private set; }

    public bool IsPending => State == TwoFactorDisableState.Pending;

    public void Cancel(string reason, DateTime now)
    {
        State = TwoFactorDisableState.Cancelled;
        CancelledAt = now;
        CancelReason = reason;
    }

    public void MarkExecuted(DateTime now)
    {
        State = TwoFactorDisableState.Executed;
        ExecutedAt = now;
    }

    public void MarkHalfReminderSent(DateTime now) => HalfReminderSentAt = now;

    public void MarkFinalReminderSent(DateTime now) => FinalReminderSentAt = now;

    public static class Reasons
    {
        public const string User = "user";
        public const string NotMe = "not_me";
        public const string SecondStep = "second_step";
        public const string Reset = "reset";
        public const string AccountChanged = "account_changed";
    }
}
