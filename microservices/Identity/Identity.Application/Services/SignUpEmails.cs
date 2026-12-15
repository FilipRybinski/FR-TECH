using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;

namespace Identity.Application.Services;

/// <summary>Decides in the queue, away from the requester, whether the mailbox receives a link, a notice or nothing.</summary>
public sealed class SignUpEmails(
    IAccountRepository accounts,
    IUserIdentityRepository users,
    ISignUpCounterRepository counters,
    ISignUpTicketRepository tickets,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<AccountLinksConfiguration> links,
    IOptions<SignUpLimitsConfiguration> limits,
    IOptions<SignInCodeConfiguration> features,
    TimeProvider timeProvider)
{
    public async Task<AccountEmailOutcome> SendAsync(SendAccountEmail message, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (!features.Value.SignUpLinkEnabled || message.RequestedAt is not { } requestedAt
            || now - requestedAt >= SignUpTicketSecrets.LinkIssueWindow)
        {
            return AccountEmailOutcome.NotNeeded;
        }

        var adminRequest = message.UserId != Guid.Empty;
        var address = adminRequest ? (await users.GetEmailRecipientAsync(message.UserId, cancellationToken))?.Email : message.Email;
        if (address is null) return AccountEmailOutcome.UserGone;

        var email = _Identity.NormalizeEmail(address);
        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        if (adminRequest && (user?.Id != message.UserId || user.IsDeleted || user.IsEmailConfirmed))
        {
            return AccountEmailOutcome.NotNeeded;
        }

        var exists = user is { IsEmailConfirmed: true };
        if (user is null ? await accounts.IsEmailTakenAsync(email, Guid.Empty, cancellationToken)
                       : !exists && !CanClaim(user, now))
        {
            return AccountEmailOutcome.NotNeeded;
        }

        var language = message.Language ?? PreferenceValues.ToValue(user?.Preferences?.Language ?? UserPreferences.DefaultLanguage);
        var configured = limits.Value;
        var accepted = await unitOfWork.TryExecuteInTransactionAsync(async ct =>
        {
            if (!await counters.TryReserveCooldownAsync($"cooldown:{email}", configured.Cooldown, now, ct)
                || !await counters.TryReserveAsync($"address:{email}", configured.PerAddressPerDay, now, ct))
            {
                return false;
            }

            AccountNoticeEmail notice;
            if (exists)
            {
                if (!await counters.TryReserveAsync($"exists:{email}", configured.ExistsNoticesPerAddressPerDay, now, ct))
                {
                    return false;
                }

                notice = new AccountNoticeEmail(message.Id, email, AccountNoticeKind.AccountExists, Language: language,
                    ActionUrl: links.Value.SignInUrl, SecurityUrl: links.Value.ForgotPasswordUrl);
            }
            else
            {
                var ticket = await tickets.TryIssueAsync(email, message.Id, SignUpMethod.Link, language, now,
                    SignUpTicketSecrets.LinkIssueWindow, configured.Cooldown, ct);
                if (ticket is not SignUpTicketIssue.Issued) return false;

                notice = new AccountNoticeEmail(message.Id, email, AccountNoticeKind.SignUpLink, Language: language);
            }

            await publisher.PublishAsync(notice, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);
        return accepted ? AccountEmailOutcome.Sent : AccountEmailOutcome.Throttled;
    }

    internal static bool CanClaim(_Identity? user, DateTime now) =>
        user is null || (!user.IsEmailConfirmed && !user.IsDeleted && !user.IsDeactivated && !user.IsBlockedAt(now));
}
