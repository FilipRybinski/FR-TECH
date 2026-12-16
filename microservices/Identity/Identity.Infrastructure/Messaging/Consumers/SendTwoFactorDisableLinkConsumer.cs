using Identity.Application.Account;
using Identity.Application.Messages;
using MassTransit;

namespace Identity.Infrastructure.Messaging.Consumers;

/// <summary>
/// Decides whether the address gets the mailbox-proof link of D1 and hands the mail to Mailer, which asks for the link when it
/// sends. Exceptions propagate, so MassTransit retries; the outcomes are final and logged by <see cref="TwoFactorDisableLinkMails"/>.
/// </summary>
internal sealed class SendTwoFactorDisableLinkConsumer(TwoFactorDisableLinkMails mails) : IConsumer<SendTwoFactorDisableLink>
{
    public Task Consume(ConsumeContext<SendTwoFactorDisableLink> context) => mails.SendAsync(context.Message, context.CancellationToken);
}
