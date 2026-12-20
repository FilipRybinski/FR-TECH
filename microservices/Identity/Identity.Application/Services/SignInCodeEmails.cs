using Identity.Application.Messages;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
    ISignUpTicketRepository tickets,
    ISignUpCounterRepository counters,
    IUnitOfWork unitOfWork,
    IOptions<SignInCodeConfiguration> features,
    IOptions<SignUpLimitsConfiguration> limits,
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
        if (features.Value.SignUpEnabled && !message.Reauth && user is not { IsEmailConfirmed: true })
        {
            return await SignUpAsync(message, user, now, cancellationToken);
        }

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
            new AccountNoticeEmail(message.Id, user.Email,
                message.Reauth ? AccountNoticeKind.ReauthCode : AccountNoticeKind.SignInCode,
                Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
                UserId: user.Id, ExpiresAt: message.ExpiresAt),
            message.Id, cancellationToken);
        logger.LogInformation("Sign-in code request {RequestId} handed to Mailer", message.Id);
        return SignInCodeEmailOutcome.Sent;
    }

    /// <summary>
    /// An address without a confirmed account: a registration code, when the switch is on and the request was admitted by the
    /// budgets of the registration pool. The ticket (the generation is this message's id), the address and cooldown counters and
    /// the notice for Mailer are one transaction: everything or nothing. The code itself is made when Mailer asks.
    /// </summary>
    private async Task<SignInCodeEmailOutcome> SignUpAsync(SendSignInCode message, _Identity? user, DateTime now,
        CancellationToken cancellationToken)
    {
        if (!message.Admitted)
        {
            logger.LogInformation("Sign-in code request {RequestId} not mailed: {Reason}", message.Id, "NotAdmitted");
            return SignInCodeEmailOutcome.NotEligible;
        }

        if (user is null ? await accounts.IsEmailTakenAsync(message.Email, Guid.Empty, cancellationToken)
                         : !SignUpEmails.CanClaim(user, now))
        {
            logger.LogInformation("Sign-in code request {RequestId} not mailed: {Reason}", message.Id, "NotClaimable");
            return SignInCodeEmailOutcome.NotEligible;
        }

        var language = PreferenceValues.ToValue(
            PreferenceValues.TryParseLanguage(message.Language, out var chosen) ? chosen : UserPreferences.DefaultLanguage);
        var configured = limits.Value;
        var sent = await unitOfWork.TryExecuteInTransactionAsync(async ct =>
        {
            if (!await counters.TryReserveCooldownAsync($"cooldown:{message.Email}", configured.Cooldown, now, ct)
                || !await counters.TryReserveAsync($"address:{message.Email}", configured.PerAddressPerDay, now, ct)
                || await tickets.TryIssueAsync(message.Email, message.Id, SignUpMethod.Code, language, now, configured.TicketLifetime,
                    configured.Cooldown, ct) is not SignUpTicketIssue.Issued)
            {
                return false;
            }

            await publisher.PublishAsync(
                new AccountNoticeEmail(message.Id, message.Email, AccountNoticeKind.SignInCode, Language: language,
                    ExpiresAt: message.ExpiresAt),
                message.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);
        logger.LogInformation("Sign-in code request {RequestId} {Outcome}", message.Id, sent ? "handed to Mailer" : "held back");
        return sent ? SignInCodeEmailOutcome.Sent : SignInCodeEmailOutcome.NotEligible;
    }
}
