using Identity.Application.Messages;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;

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
    IMessagePublisher publisher,
    TimeProvider timeProvider) : ISignInCodeEmails
{
    public async Task<SignInCodeEmailOutcome> SendAsync(SendSignInCode message, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (message.ExpiresAt <= now)
        {
            return SignInCodeEmailOutcome.Expired;
        }

        // A deactivated account or one the user deleted themselves gets the code too: signing in is how it is restored (D-U8).
        if (await accounts.GetForSignInAsync(message.Email, cancellationToken) is not { } user
            || !user.IsEmailConfirmed || user.IsBlockedAt(now))
        {
            return SignInCodeEmailOutcome.NotEligible;
        }

        // No code here: Mailer fetches it from Identity when it sends (IssueSignInCode), so it is never queued or stored
        // in plain text. The id is the request id, so a retry replaces its own code instead of hitting the cooldown.
        await publisher.PublishAsync(
            new AccountNoticeEmail(message.Id, user.Email, AccountNoticeKind.SignInCode,
                Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
                UserId: user.Id, ExpiresAt: message.ExpiresAt),
            message.Id, cancellationToken);
        return SignInCodeEmailOutcome.Sent;
    }
}
