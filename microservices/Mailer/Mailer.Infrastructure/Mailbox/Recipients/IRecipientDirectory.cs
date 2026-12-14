namespace Mailer.Infrastructure.Mailbox.Recipients;

/// <summary>The recipient as Identity knows them right now: address, first name and language of the e-mail.</summary>
internal sealed record Recipient(string Email, string Name, string Language, bool EmailConfirmed);

/// <summary>
/// Looks a recipient up by user id at the moment of sending, for e-mails that carry only the id (never a stored address).
/// </summary>
internal interface IRecipientDirectory
{
    /// <summary>Null when the user no longer exists. A temporary failure of Identity throws, so the message is retried.</summary>
    Task<Recipient?> FindAsync(Guid userId, CancellationToken cancellationToken);
}
