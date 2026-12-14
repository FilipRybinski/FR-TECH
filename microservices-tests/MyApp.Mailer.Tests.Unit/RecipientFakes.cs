using Mailer.Infrastructure.Mailbox.Recipients;

namespace MyApp.Mailer.Tests.Unit;

/// <summary>Stands in for the Identity lookup of the current owner of an address.</summary>
internal sealed class FakeRecipientDirectory(Recipient? current = null) : IRecipientDirectory
{
    public Recipient? Current { get; set; } = current;

    public Exception? Failure { get; set; }

    public List<Guid> AskedFor { get; } = [];

    public Task<Recipient?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        AskedFor.Add(userId);
        return Failure is null ? Task.FromResult(Current) : Task.FromException<Recipient?>(Failure);
    }
}
