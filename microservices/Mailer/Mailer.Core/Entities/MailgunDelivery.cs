namespace Mailer.Core.Entities;

public sealed class MailgunDelivery(string eventKey, string replayTokenHash, string recipient, string status, DateTime occurredAt)
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string EventKey { get; private set; } = eventKey;
    public string ReplayTokenHash { get; private set; } = replayTokenHash;
    public string Recipient { get; private set; } = recipient;
    public string Status { get; private set; } = status;
    public DateTime OccurredAt { get; private set; } = occurredAt;
}
