using Identity.Application.Messages;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Logging;

namespace Identity.Application.Services;

/// <summary>What happened to a <see cref="SendSignInCode"/> request.</summary>
public enum SignInCodeEmailOutcome
{
    /// <summary>The account is eligible; the request was handed to Mailer (through the outbox), which asks for the code when it sends.</summary>
    Sent,

    /// <summary>The request waited longer than the code would live.</summary>
    Expired,

    /// <summary>No account for the address, or it is unconfirmed, blocked or deleted by an administrator.</summary>
    NotEligible,
}

/// <summary>Decides in the background whether an address gets a code; runs in a queue consumer, which retries failures.</summary>
public interface ISignInCodeEmails
{
    Task<SignInCodeEmailOutcome> SendAsync(SendSignInCode message, CancellationToken cancellationToken);
}

internal sealed class SignInCodeEmails(
    IAccountRepository accounts,
    IEmailSignInCodeRepository codes,
    IMessagePublisher publisher,
    TimeProvider timeProvider,
    ILogger<SignInCodeEmails> logger) : ISignInCodeEmails
{
    public async Task<SignInCodeEmailOutcome> SendAsync(SendSignInCode message, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (message.ExpiresAt <= now)
        {
            logger.LogInformation("Sign-in code request {RequestId} not mailed: {Reason}", message.Id, "Expired");
            return SignInCodeEmailOutcome.Expired;
        }

        // A deactivated account or one the user deleted themselves gets the code too: signing in is how it is restored (D-U8).
        // The reason goes to the log with the request id only: never the address and never the code.
        var user = await accounts.GetForSignInAsync(message.Email, cancellationToken);
        if (user is null || !user.IsEmailConfirmed || user.IsBlockedAt(now))
        {
            logger.LogInformation("Sign-in code request {RequestId} not mailed: {Reason}", message.Id,
                user is null ? "NoAccount" : !user.IsEmailConfirmed ? "Unconfirmed" : "Blocked");
            return SignInCodeEmailOutcome.NotEligible;
        }

        // Bind the saved request and queue the notice together, in the consumer's outbox transaction.
        if (!await codes.TryBindRequestAsync(message.Id, message.Email, user.Id, user.AccessStamp, now, cancellationToken))
        {
            logger.LogInformation("Sign-in code request {RequestId} not mailed: {Reason}", message.Id, "RequestNotBound");
            return SignInCodeEmailOutcome.NotEligible;
        }

        // Mailer fetches the code from Identity at delivery. The notice carries only the request reference.
        await publisher.PublishAsync(
            new AccountNoticeEmail(message.Id, user.Email, AccountNoticeKind.SignInCode,
                Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
                UserId: user.Id, ExpiresAt: message.ExpiresAt),
            message.Id, cancellationToken);
        logger.LogInformation("Sign-in code request {RequestId} handed to Mailer", message.Id);
        return SignInCodeEmailOutcome.Sent;
    }
}
