using Identity.Application.Messages;
using Identity.Application.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Messaging.Consumers;

/// <summary>
/// Decides whether the address gets a sign-in code and hands the request to Mailer, which fetches the code when it sends.
/// Exceptions (RabbitMQ unreachable) propagate, so MassTransit retries the message; the outcomes are final and only logged.
/// The log carries neither the address nor a code (a code never exists in this service's messages).
/// </summary>
internal sealed class SendSignInCodeConsumer(
    ISignInCodeEmails signInCodeEmails,
    ILogger<SendSignInCodeConsumer> logger) : IConsumer<SendSignInCode>
{
    public async Task Consume(ConsumeContext<SendSignInCode> context)
    {
        var message = context.Message;
        var outcome = await signInCodeEmails.SendAsync(message, context.CancellationToken);
        logger.LogInformation("Sign-in code request {EmailId}: {Outcome}", message.Id, outcome);
    }
}
