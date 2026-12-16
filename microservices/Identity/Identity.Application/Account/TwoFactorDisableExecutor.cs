using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Core.Access;

namespace Identity.Application.Account;

/// <summary>
/// The background step of D1: sends the two reminders of a waiting request and switches two-step verification off when the
/// deadline has come. Every account is handled in its own transaction with its row locked and everything read again under the
/// lock, so two instances, a cancel and a sign-in at the same moment give exactly one outcome. Idle while the feature is off.
/// </summary>
public sealed class TwoFactorDisableExecutor(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IUserSessionRepository sessions,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<TwoFactorDisableConfiguration> options,
    TimeProvider timeProvider,
    ILogger<TwoFactorDisableExecutor> logger)
{
    /// <summary>The least time between the final reminder and the switch-off (N1).</summary>
    private static readonly TimeSpan FinalReminderGrace = TimeSpan.FromHours(24);

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>One pass over what is due; returns how many accounts it touched.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return 0;
        }

        var touched = 0;
        foreach (var userId in await requests.GetDueUserIdsAsync(Now, settings.ExecutorBatchSize, cancellationToken))
        {
            var changed = false;
            try
            {
                await unitOfWork.ExecuteInTransactionAsync(async ct => changed = await HandleAsync(userId, ct), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One failing account must not hold back the next ones; no account data in the log (the id is not personal data).
                logger.LogWarning(exception, "Two-factor switch-off could not be processed for one account; going on with the next ones");
                continue;
            }

            if (changed)
            {
                touched++;
            }
        }

        await requests.DeleteStaleLinksAsync(Now - TimeSpan.FromDays(30), cancellationToken);
        return touched;
    }

    private async Task<bool> HandleAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await accounts.GetForUpdateLockedAsync(userId, cancellationToken);
        var now = Now;
        if (user is null)
        {
            // Deleted for good: nothing to switch off, nothing to remind.
            await requests.CancelPendingAsync(userId, TwoFactorDisableRequest.Reasons.AccountChanged, now, cancellationToken);
            return true;
        }

        var request = await requests.GetPendingAsync(userId, cancellationToken);
        if (request is null)
        {
            return false;
        }

        if (!TwoFactorDisableRules.CanRequest(user, now))
        {
            // Defense in depth: the changes that make an account ineligible cancel the request themselves.
            request.Cancel(TwoFactorDisableRequest.Reasons.AccountChanged, now);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return true;
        }

        var sent = false;
        if (request.HalfReminderSentAt is null && (request.HalfReminderAt <= now || request.DeadlineAt <= now))
        {
            await RemindAsync(user, request, AccountNoticeKind.TwoFactorDisableReminderHalf, now, cancellationToken);
            request.MarkHalfReminderSent(now);
            sent = true;
        }

        if (request.FinalReminderSentAt is null && (request.FinalReminderAt <= now || request.DeadlineAt <= now))
        {
            await RemindAsync(user, request, AccountNoticeKind.TwoFactorDisableReminderFinal, now, cancellationToken);
            request.MarkFinalReminderSent(now);
            sent = true;
        }

        // N1: the switch-off waits until the user has had the final reminder for a full day, so a long outage of the service or
        // a flag turned off and on again can never skip the warnings; missing reminders go out first and execution is postponed.
        if (request.DeadlineAt <= now && !sent && request.FinalReminderSentAt <= now - FinalReminderGrace)
        {
            await ExecuteAsync(user, request, now, cancellationToken);
            return true;
        }

        if (sent)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return sent;
    }

    /// <summary>W3: switches it off, ends every session, forgets the trusted browsers, drops the backup codes, says so.</summary>
    private async Task ExecuteAsync(_Identity user, TwoFactorDisableRequest request, DateTime now, CancellationToken cancellationToken)
    {
        user.DisableTwoFactor();
        user.RenewSessions(now);
        request.MarkExecuted(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Trusted browsers are the known-browser rows' trust columns: RevokeAll forgets the browsers, ClearTrust the grants.
        await sessions.RevokeAllAsync(user.Id, null, null, now, cancellationToken);
        await sessions.ClearTrustAsync(user.Id, cancellationToken);

        await publisher.PublishAsync(new UserAccessChanged(user.Id, user.AccessStamp, user.AccessChangedAt ?? now), cancellationToken);
        await publisher.PublishAsync(
            new AccountNoticeEmail(Guid.CreateVersion7(), user.Email, AccountNoticeKind.TwoFactorDisableExecuted,
                Language: TwoFactorDisableRules.Language(user), Date: now, UserId: user.Id),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>One reminder: its own "To nie ja" link row, whose id is the id of the mail.</summary>
    private async Task RemindAsync(_Identity user, TwoFactorDisableRequest request, AccountNoticeKind kind, DateTime now,
        CancellationToken cancellationToken)
    {
        var link = new TwoFactorDisableLink(Guid.CreateVersion7(), user.Id, TwoFactorDisableLinkKind.NotMe, request.Id, now);
        requests.Add(link);
        await publisher.PublishAsync(
            new AccountNoticeEmail(link.Id, user.Email, kind, Date: request.DeadlineAt,
                Language: TwoFactorDisableRules.Language(user), UserId: user.Id),
            link.Id, cancellationToken);
    }
}
