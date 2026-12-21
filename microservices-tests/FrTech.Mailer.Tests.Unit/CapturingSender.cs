using Mailer.Infrastructure.Mailbox.Sending;
using MimeKit;

namespace FrTech.Mailer.Tests.Unit;

/// <summary>Keeps the messages instead of sending them.</summary>
internal sealed class CapturingSender : IEmailSender
{
    public List<MimeMessage> Sent { get; } = [];

    public Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        Sent.Add(message);
        return Task.CompletedTask;
    }
}
