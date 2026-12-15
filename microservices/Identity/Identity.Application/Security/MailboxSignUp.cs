using System.Security.Cryptography;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Shared.Core.Access;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <param name="Method">Which proof of the mailbox is presented.</param>
/// <param name="Email">Normalized address of the ticket (code); a link's address comes from its ticket.</param>
/// <param name="RequestId">Generation of the code ticket (code); ignored for a link.</param>
/// <param name="SecretHash">Hash of the link secret (link only).</param>
/// <param name="SecuredPassword">The password the person chose on the link screen, already hashed; null = none (code).</param>
/// <param name="ClientKey">Caller address for the activation limit per client; null = no per-client count.</param>
public sealed record MailboxSignUpRequest(SignUpMethod Method, string? Email, Guid RequestId, byte[]? SecretHash,
    string? SecuredPassword, string? ClientKey, string? Language = null);

/// <summary>The account the ticket activated; <paramref name="Created"/> is false for a takeover of an unconfirmed one.</summary>
public sealed record MailboxSignUpResult(_Identity User, bool Created);

/// <summary>
/// The one place where a proven mailbox becomes an account (plan §1.4, §4.2), for a code and for a link. One transaction, in
/// this lock order: (1) the ticket is consumed with one conditional UPDATE; (2) the activation limits are counted; (3) the
/// account row of the address is locked; (4) the account is created, or an unconfirmed one is claimed (new stamp, sessions and
/// codes ended); any other state ends in a refusal. Nothing leaves the process inside the transaction. A failure at any step
/// rolls everything back, including the ticket, so the same code or link works again. A confirmed account is never changed here.
/// The caller starts the session afterwards (a second transaction that re-checks the stamp) and sets cookies only after it.
/// </summary>
public sealed class MailboxSignUp(
    ISignUpTicketRepository tickets,
    ISignUpCounterRepository counters,
    IAccountRepository accounts,
    IUserIdentityRepository identities,
    IRoleRepository roles,
    IUserSessionRepository sessions,
    IEmailSignInCodeRepository signInCodes,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IPasswordManager passwordManager,
    TimeProvider timeProvider,
    IOptions<SignUpLimitsConfiguration> limits,
    IOptions<TermsConfiguration> terms)
{
    public async Task<MailboxSignUpResult> ActivateAsync(MailboxSignUpRequest request, CancellationToken cancellationToken)
    {
        // Slow on purpose, so outside the transaction: a code gives an account a random password nobody knows.
        var securedPassword = request.SecuredPassword
                              ?? passwordManager.Secure(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var knowsPassword = request.SecuredPassword is not null;
        var role = await roles.GetDefaultRoleAsync(cancellationToken);

        MailboxSignUpResult? result = null;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;

            // (1) The ticket: one conditional UPDATE decides which of several identical requests wins.
            string email;
            string language;
            if (request.Method == SignUpMethod.Link)
            {
                var claim = request.SecretHash is null ? null : await tickets.TryConsumeLinkAsync(request.SecretHash, now, ct);
                if (claim is null) throw Refused(request.Method);
                (email, language) = (claim.Email, claim.Language);
            }
            else
            {
                if (request.Email is null
                    || !await tickets.TryConsumeAsync(request.Email, request.RequestId, SignUpMethod.Code,
                        limits.Value.MaxCodeAttempts, now, ct))
                {
                    throw Refused(request.Method);
                }

                email = request.Email;
                language = (await tickets.GetAsync(email, ct))?.Language ?? string.Empty;
            }

            // (2) The activation limits, rolled back with the ticket when exceeded.
            await ReserveActivationAsync(request.ClientKey, now, ct);

            // (3) + (4) The account row of the address.
            var termsVersion = terms.Value.CurrentVersion;
            var chosenLanguage = PreferenceValues.TryParseLanguage(request.Language ?? language, out var parsed) ? parsed : (UserLanguage?)null;
            var user = await accounts.GetForClaimAsync(email, ct);
            if (user is null)
            {
                var created = new _Identity(email, securedPassword, role.Id, termsVersion, now);
                created.ConfirmEmail(now);
                if (!knowsPassword) created.MarkPasswordUnknown();
                created.SetPreferences(UserPreferences.CreateDefault(created.Id, chosenLanguage, now));
                try
                {
                    await identities.AddAsync(created, ct);
                }
                catch (UserAlreadyExistsException)
                {
                    // Another sign-up (e.g. with Google) created the address between our lock and our insert.
                    throw Refused(request.Method);
                }

                result = new MailboxSignUpResult(created, Created: true);
                return;
            }

            if (user.IsEmailConfirmed || user.IsDeleted || user.IsBlockedAt(now) || user.IsDeactivated)
            {
                throw Refused(request.Method);
            }

            user.ClaimByMailbox(securedPassword, knowsPassword, termsVersion, now);
            if (chosenLanguage is { } lang)
            {
                if (user.Preferences is null)
                {
                    user.SetPreferences(UserPreferences.CreateDefault(user.Id, lang, now));
                }
                else
                {
                    user.Preferences.Update(null, lang, null, null, now);
                }
            }

            await publisher.PublishAsync(new UserAccessChanged(user.Id, user.AccessStamp, user.AccessChangedAt ?? now), ct);
            await unitOfWork.SaveChangesAsync(ct);
            // Whoever created the row before has no session and no code that outlives the claim.
            await sessions.RevokeAllAsync(user.Id, null, null, now, ct);
            await signInCodes.DeleteForUserAsync(user.Id, ct);
            result = new MailboxSignUpResult(user, Created: false);
        }, cancellationToken);

        return result ?? throw new InvalidOperationException("The sign-up transaction finished without a result.");
    }

    private async Task ReserveActivationAsync(string? clientKey, DateTime now, CancellationToken cancellationToken)
    {
        var configured = limits.Value;
        var allowed = await counters.TryReserveAsync("activate-global", configured.ActivationsGlobalPerDay, now, cancellationToken);
        if (allowed && clientKey is not null)
        {
            allowed = await counters.TryReserveAsync($"activate-ip:{clientKey}", configured.ActivationsPerIpPerDay, now, cancellationToken);
        }

        if (!allowed)
        {
            throw new TooManySignInAttemptsException(now.Date.AddDays(1) - now);
        }
    }

    /// <summary>The same answer for every reason (unknown, used, expired, wrong state), so it tells nothing about the address.</summary>
    private static Exception Refused(SignUpMethod method) =>
        method == SignUpMethod.Link ? new InvalidAccountLinkException() : new InvalidSignInCodeException();
}
