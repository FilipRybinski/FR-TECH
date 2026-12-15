namespace Notification.Core.Entities;

/// <summary>
/// One send from the admin panel to chosen users ("Wysłane"): the same message as a personal notification for each
/// recipient (<see cref="NotificationItem.BatchId"/>), with the counts the history shows.
/// </summary>
public sealed class NotificationBatch
{
    private NotificationBatch()
    {
    }

    public NotificationBatch(Guid id, string title, DateTime createdAt, Guid createdById, string? createdByEmail,
        int total, int sent, int failed)
    {
        Id = id;
        Title = title.Trim();
        CreatedAt = createdAt;
        CreatedById = createdById;
        CreatedByEmail = createdByEmail;
        Total = total;
        Sent = sent;
        Failed = failed;
    }

    public Guid Id { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public Guid CreatedById { get; private set; }
    public string? CreatedByEmail { get; private set; }
    public int Total { get; private set; }
    public int Sent { get; private set; }
    public int Failed { get; private set; }

    /// <summary>E-mails actually queued (the recipient allows them and was not e-mailed recently).</summary>
    public int Emailed { get; private set; }
}
