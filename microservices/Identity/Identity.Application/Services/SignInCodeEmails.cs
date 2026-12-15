using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;

namespace Identity.Application.Services;

/// <summary>What happened to a <see cref="SendSignInCode"/> request.</summary>
public enum SignInCodeEmailOutcome
{
    /// <summary>The code was stored and its e-mail handed to Mailer (through the outbox).</summary>
    Sent,

    /// <summary>The request waited longer than the code would live.</summary>
    Expired,

    /// <summary>The account is gone, unconfirmed or blocked now.</summary>
    NotEligible,

    /// <summary>The cooldown or the hourly limit of the account holds the request back; the previous code stays.</summary>
    Throttled,
}

/// <summary>Makes the code in the background and mails it; runs in a queue consumer, which retries failures.</summary>
public interface ISignInCodeEmails
{
    Task<SignInCodeEmailOutcome> SendAsync(SendSignInCode message, CancellationToken cancellationToken);
}

internal sealed class SignInCodeEmails(
    IAccountRepository accounts,
    EmailSignInCodes codes,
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
        if (await accounts.GetForUpdateAsync(message.UserId, cancellationToken, includeDeletedBySelf: true) is not { } user
            || !user.IsEmailConfirmed || user.IsBlockedAt(now))
        {
            return SignInCodeEmailOutcome.NotEligible;
        }

        if (await codes.IssueAsync(user.Id, message.Id, message.ExpiresAt, cancellationToken) is not { } code)
        {
            return SignInCodeEmailOutcome.Throttled;
        }

        // The id is the request id, so Mailer sees a retried publish as the same e-mail. The code is only in this message.
        await publisher.PublishAsync(
            new AccountNoticeEmail(message.Id, user.Email, AccountNoticeKind.SignInCode,
                Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
                ValidFor: message.ExpiresAt - now, Code: code),
            message.Id, cancellationToken);
        return SignInCodeEmailOutcome.Sent;
    }
}
