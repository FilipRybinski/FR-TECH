using Identity.Application.Messages;
using Identity.Application.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Messaging.Consumers;

/// <summary>
/// Makes the sign-in code and hands its e-mail to Mailer. Exceptions (RabbitMQ unreachable) propagate, so MassTransit retries
/// the message; the outcomes below are final and only logged. The log never carries the code or the address.
/// </summary>
internal sealed class SendSignInCodeConsumer(
    ISignInCodeEmails signInCodeEmails,
    ILogger<SendSignInCodeConsumer> logger) : IConsumer<SendSignInCode>
{
    public async Task Consume(ConsumeContext<SendSignInCode> context)
    {
        var message = context.Message;
        var outcome = await signInCodeEmails.SendAsync(message, context.CancellationToken);
        logger.LogInformation("Sign-in code e-mail {EmailId} for user {UserId}: {Outcome}", message.Id, message.UserId, outcome);
    }
}
