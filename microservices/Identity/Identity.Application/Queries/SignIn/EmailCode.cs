using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <summary>
/// "Zaloguj kodem z e-maila", step 1 (docs/ARCHITECTURE.md § 3.2 D-U11): asks for a six-digit code. The answer is the
/// same whether or not the address has an account, is confirmed or blocked, and whether a code is mailed or the cooldown
/// holds it back.
/// </summary>
public sealed record RequestEmailCode(string Email, string? Language = null) : ICommand;

public sealed class RequestEmailCodeHandler(
    SignInThrottle throttle,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IEmailSignInCodeRepository codes,
    ISignUpCounterRepository counters,
    IRequestClient client,
    IRequestLanguage requestLanguage,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> options,
    IOptions<SignUpLimitsConfiguration> limits,
    ILogger<RequestEmailCodeHandler>? logger = null) : ICommandHandler<RequestEmailCode>
{
    public async Task HandleAsync(RequestEmailCode command, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(command.Email);

        // Only the counter of codes counts here: a locked password does not block a request for a code. A locked counter is
        // refused for every address alike, existing or not.
        await throttle.EnsureAllowedAsync(SignInCounter.EmailCode, email, cancellationToken);

        // The queueing work is the same for every address. Delivery eligibility, cooldown and quota are decided in the background.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var lifetime = options.Value.CodeLifetime <= SignInCodeConfiguration.MaximumCodeLifetime
            ? options.Value.CodeLifetime : SignInCodeConfiguration.MaximumCodeLifetime;

        if (!options.Value.SignUpEnabled)
        {
            var plain = new EmailSignInCodeRequest(Guid.CreateVersion7(), email, now + lifetime);
            codes.AddRequest(plain);
            await publisher.PublishAsync(new SendSignInCode(plain.Id, plain.Email, plain.ExpiresAt), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        // Registration by code is on (plan § 1.1, § 3): every accepted request takes one unit of the network budget and, when
        // that passed, one of the service budget, without reading any account. The units are never returned, so the counters
        // do not depend on the state of any address. A refused request is still answered the same way and queued, but it can
        // only ever reach an existing account (Admitted false).
        var language = PreferenceValues.TryParseLanguage(command.Language, out var chosen) ? chosen : requestLanguage.Get();
        var languageValue = PreferenceValues.ToValue(language ?? UserPreferences.DefaultLanguage);
        var clientKey = SignUpNetwork.Key(client.IpAddress);
        var poolCount = 0;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            poolCount = 0;
            var admitted = await counters.TryReserveAsync($"ip:{clientKey}", limits.Value.PerIpPerDay, now, ct)
                           && (poolCount = await counters.ReserveAsync("global", limits.Value.GlobalPerDay, now, ct)) > 0;
            var request = new EmailSignInCodeRequest(Guid.CreateVersion7(), email, now + lifetime, admitted, languageValue);
            codes.AddRequest(request);
            await publisher.PublishAsync(
                new SendSignInCode(request.Id, request.Email, request.ExpiresAt, admitted, languageValue), ct);
            await unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        // After the commit: a count from a transaction that rolled back would warn about a unit that was returned.
        MailPoolWarning.Report(logger, poolCount, limits.Value.GlobalPerDay);
    }
}

/// <summary>
/// "Zaloguj kodem z e-maila", step 2: the address and the code. A right code goes on like a right password
/// (<see cref="SignInFlow"/>: two-step verification when it is on, "Aktywuj konto" for a deactivated account, else a
/// session). Wrong codes count toward the e-mail-code counter, independent of how often a new code is issued.
/// </summary>
public sealed record SignInWithEmailCode(string Email, string Code, bool RememberMe = false, bool AcceptTerms = false,
    string? TermsVersion = null, string? Language = null) : IQuery<SignInOutcome>
{
    // The code is a credential: it is never printed with the request.
    public override string ToString() => nameof(SignInWithEmailCode);
}

public sealed class SignInWithEmailCodeHandler(
    SignInFlow flow,
    SignInThrottle throttle,
    EmailSignInCodes codes,
    IAccountRepository accounts,
    SignInCodeCheck codeCheck,
    MailboxSignUp signUp,
    IRequestClient client,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> features,
    IOptions<TermsConfiguration> terms) : IQueryHandler<SignInWithEmailCode, SignInOutcome>
{
    public async Task<SignInOutcome> HandleAsync(SignInWithEmailCode query, CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(query.Email);

        var attempt = await throttle.ReserveAsync(SignInCounter.EmailCode, email, cancellationToken);

        var user = await accounts.GetForSignInAsync(email, cancellationToken);
        var code = EmailSignInCodes.Normalize(query.Code);
        var guess = code ?? new string('0', EmailSignInCodes.Length);
        bool accepted;
        if (features.Value.SignUpEnabled)
        {
            // One statement and one comparison for every state of the address (plan KON-01 closing, B).
            var confirmed = user is { IsEmailConfirmed: true };
            var check = await codeCheck.CheckAsync(confirmed ? user!.Id : null, user?.AccessStamp ?? Guid.Empty, email, guess,
                cancellationToken);
            if (!confirmed)
            {
                return await SignUpWithCodeAsync(query, email, code is not null && check.Kind == CodeCheckKind.Ticket
                    ? check.RequestId : null, attempt, cancellationToken);
            }

            accepted = check.Kind == CodeCheckKind.Account && code is not null
                       && await codes.ConsumeAsync(user!.Id, user.AccessStamp, check.RequestId, cancellationToken);
        }
        else
        {
            // The same work for an unknown address, an account without a code and a malformed code.
            accepted = await codes.TryUseAsync(user?.Id ?? Guid.Empty, user?.AccessStamp ?? Guid.Empty, guess, cancellationToken)
                       && code is not null && user is { IsEmailConfirmed: true };
        }

        if (!accepted)
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidSignInCodeException();
        }

        // With two-step verification still pending, return just the slot for this correct code.
        await throttle.ReleaseAsync(attempt, clearEarlier: !user!.IsTwoFactorEnabled, cancellationToken);

        // Checked after the code, so only the owner of the mailbox learns the account is blocked.
        if (user.IsBlockedAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
        }

        try
        {
            return await flow.ContinueAsync(user, query.RememberMe, SessionMethod.EmailCode, skipTwoFactor: false, cancellationToken);
        }
        catch (AccountChangedException)
        {
            // The account changed (an address change, a new password) after the code was checked: the code is used up and no
            // session was started. Same answer as for a dead code; the user asks for a new one.
            throw new InvalidSignInCodeException();
        }
    }

    /// <summary>
    /// An address without a confirmed account (plan § 1.3, § 1.4). One counted guess against the code ticket of the address and one
    /// constant-time comparison, like the sign-in of an existing account; a wrong, expired, used, replaced or missing code is the
    /// same <c>INVALID_SIGN_IN_CODE</c> with the same lockout growth. After a right code the terms are checked: a missing
    /// acceptance or another version is <c>TERMS_CHANGED</c> and the code stays unused. Then the ticket and the account are one
    /// transaction (<see cref="MailboxSignUp"/>) and the session starts only afterwards.
    /// </summary>
    private async Task<SignInOutcome> SignUpWithCodeAsync(SignInWithEmailCode query, string email, Guid? generation,
        SignInThrottle.Attempt attempt, CancellationToken cancellationToken)
    {
        if (generation is not { } requestId)
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidSignInCodeException();
        }

        if (!query.AcceptTerms || query.TermsVersion != terms.Value.CurrentVersion)
        {
            await throttle.ReleaseAsync(attempt, clearEarlier: false, cancellationToken);
            throw new TermsChangedException();
        }

        MailboxSignUpResult activated;
        try
        {
            activated = await signUp.ActivateAsync(new MailboxSignUpRequest(SignUpMethod.Code, email, requestId, null, null,
                SignUpNetwork.Key(client.IpAddress), query.Language), cancellationToken);
        }
        catch (TooManySignInAttemptsException)
        {
            // The code was right and stays unused (the transaction rolled back): only the activation limit refused.
            await throttle.ReleaseAsync(attempt, clearEarlier: false, cancellationToken);
            throw;
        }

        await throttle.ReleaseAsync(attempt, clearEarlier: true, cancellationToken);
        try
        {
            // The activation committed before this read. The session needs the row as the sign-in flow loads it (role, preferences),
            // but only if it is still the account the activation wrote: same Id and the same access stamp. Any change in between
            // (block, password, address, role, modules, ended sessions) renews the stamp or replaces the row, and then the code
            // that was used for the old state starts no session. A change after this read is refused by the stamp check under
            // the row lock in the session transaction (SessionService.StartAsync).
            var fresh = await accounts.GetForSignInAsync(email, cancellationToken);
            if (fresh is null || fresh.Id != activated.User.Id || fresh.AccessStamp != activated.User.AccessStamp)
            {
                throw new InvalidSignInCodeException();
            }

            var outcome = await flow.ContinueAsync(fresh, query.RememberMe, SessionMethod.EmailCode, skipTwoFactor: false,
                cancellationToken);
            return outcome.User is { } identity ? outcome with { User = identity with { IsNewAccount = true } } : outcome;
        }
        catch (AccountChangedException)
        {
            // The account exists but changed before the session started: no cookies; the person signs in with a new code.
            throw new InvalidSignInCodeException();
        }
    }
}
