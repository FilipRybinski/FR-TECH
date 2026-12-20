using System.ComponentModel.DataAnnotations;
using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>
/// D1, self-service switch-off of two-step verification after a delay (docs/ARCHITECTURE.md). Every handler here refuses with
/// <see cref="TwoFactorDisableUnavailableException"/> while <see cref="TwoFactorDisableConfiguration.Enabled"/> is false, except
/// reading the state and cancelling (a request made while the feature was on can always be seen and cancelled).
/// </summary>
internal static class TwoFactorDisableRules
{
    public static string Language(_Identity user) =>
        PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage);

    /// <summary>An account that may have a request: confirmed, live, active, not blocked and with two-step verification on.</summary>
    /// <summary>
    /// Queues a notice of a change that already happened together with its own "To nie ja" link row (mail id = link id; Mailer asks
    /// Identity for the secret right before it sends). Both are written by the caller's next save.
    /// </summary>
    public static Task QueueNoticeWithNotMeAsync(ITwoFactorDisableRepository requests, IMessagePublisher publisher, _Identity user,
        AccountNoticeKind kind, DateTime now, string? securityUrl, DateTime? date, CancellationToken cancellationToken,
        IRequestClient? client = null)
    {
        var (browser, os) = BrowserOf(client);
        var link = new TwoFactorDisableLink(Guid.CreateVersion7(), user.Id, TwoFactorDisableLinkKind.NotMeChange, null, now);
        requests.Add(link);
        return publisher.PublishAsync(
            new AccountNoticeEmail(link.Id, user.Email, kind, Date: date, Language: Language(user), SecurityUrl: securityUrl, Browser: browser, Os: os,
                UserId: user.Id),
            link.Id, cancellationToken);
    }

    /// <summary>
    /// The browser and system of the request that made the change, or nulls when the change was not made by a browser request
    /// or the User-Agent is not recognised (the mail then omits the row).
    /// </summary>
    public static (string? Browser, string? Os) BrowserOf(IRequestClient? client)
    {
        if (client?.UserAgent is not { } userAgent)
        {
            return (null, null);
        }

        var parsed = UserAgentParser.Parse(userAgent);
        return (parsed.Browser.Length > 0 ? parsed.Browser : null, parsed.Os.Length > 0 ? parsed.Os : null);
    }

    /// <summary>What became of the request a used mailbox link started; <see cref="InvalidAccountLinkException"/> when it started none.</summary>
    public static async Task<TwoFactorDisableCheckDto> OutcomeAsync(TwoFactorDisableLink link, ITwoFactorDisableRepository requests,
        IAccountRepository accounts, CancellationToken cancellationToken)
    {
        if (link.UsedAt is null || link.RequestId is not { } requestId
            || await requests.GetAsync(requestId, cancellationToken) is not { } request || request.UserId != link.UserId
            || await accounts.GetUntrackedAsync(link.UserId, cancellationToken) is not { } user)
        {
            throw new InvalidAccountLinkException();
        }

        var state = request.State switch
        {
            TwoFactorDisableState.Pending => TwoFactorDisableCheckDto.PendingState,
            TwoFactorDisableState.Executed => TwoFactorDisableCheckDto.Disabled,
            _ => TwoFactorDisableCheckDto.Cancelled,
        };
        return new TwoFactorDisableCheckDto(false, false, state, request.IsPending ? ToDto(request) : null, EmailMask.Mask(user.Email));
    }

    public static bool CanRequest(_Identity user, DateTime now) =>
        user.IsEmailConfirmed && !user.IsDeleted && !user.IsDeactivated && !user.IsBlockedAt(now) && user.IsTwoFactorEnabled;

    public static TwoFactorDisablePendingDto ToDto(TwoFactorDisableRequest request) => new(
        request.Id,
        request.Mode == TwoFactorDisableMode.Trusted ? TwoFactorDisablePendingDto.Trusted : TwoFactorDisablePendingDto.Untrusted,
        request.CreatedAt,
        request.DeadlineAt);
}

// ---------------------------------------------------------------------------------------------------------------------------
// Step 1: the mailbox proof link (anonymous: the user may not be able to sign in).
// ---------------------------------------------------------------------------------------------------------------------------

/// <summary>Anonymous: "send me the link that switches two-step verification off". Always answered the same way.</summary>
public sealed record RequestTwoFactorDisableLink(string Email) : ICommand;

public sealed class RequestTwoFactorDisableLinkHandler(
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<TwoFactorDisableConfiguration> options) : ICommandHandler<RequestTwoFactorDisableLink>
{
    public async Task HandleAsync(RequestTwoFactorDisableLink command, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            throw new TwoFactorDisableUnavailableException();
        }

        // Queued for every address alike: the answer and the work before it do not tell a known address from an unknown one.
        await publisher.PublishAsync(
            new SendTwoFactorDisableLink(Guid.CreateVersion7(), _Identity.NormalizeEmail(command.Email)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Decides in the background whether an address gets the mailbox-proof mail; runs in a queue consumer.</summary>
public sealed class TwoFactorDisableLinkMails(
    IAccountRepository accounts,
    ITwoFactorDisableRepository requests,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<TwoFactorDisableConfiguration> options,
    TimeProvider timeProvider,
    ILogger<TwoFactorDisableLinkMails> logger)
{
    /// <returns>True when a mail was queued.</returns>
    public async Task<bool> SendAsync(SendTwoFactorDisableLink message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var queued = false;
        string reason = "NotEligible";
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (!settings.Enabled)
            {
                reason = "Disabled";
                return;
            }

            // A retry of the same message: the row exists, nothing is added.
            if (await requests.GetLinkAsync(message.Id, ct) is not null)
            {
                reason = "Repeated";
                return;
            }

            var found = await accounts.GetForSignInAsync(message.Email, ct);
            if (found is null)
            {
                return;
            }

            // Locked like every other writer of the account, so a request that is being made at the same moment is seen.
            var user = await accounts.GetForUpdateLockedAsync(found.Id, ct);
            if (user is null || !TwoFactorDisableRules.CanRequest(user, now))
            {
                return;
            }

            if (await requests.PeekPendingAsync(user.Id, ct) is not null)
            {
                reason = "Pending";
                return;
            }

            if (await requests.LastProofLinkAtAsync(user.Id, ct) is { } last && now - last < settings.LinkRequestCooldown)
            {
                reason = "TooSoon";
                return;
            }

            requests.Add(new TwoFactorDisableLink(message.Id, user.Id, TwoFactorDisableLinkKind.MailboxProof, null, now));
            await publisher.PublishAsync(
                new AccountNoticeEmail(message.Id, user.Email, AccountNoticeKind.TwoFactorDisableLink,
                    Language: TwoFactorDisableRules.Language(user), UserId: user.Id),
                message.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);
            queued = true;
        }, cancellationToken);

        // The reason goes to the log with the request id only: never the address.
        logger.LogInformation("Two-step switch-off link request {RequestId}: {Outcome}", message.Id, queued ? "Queued" : reason);
        return queued;
    }
}

// ---------------------------------------------------------------------------------------------------------------------------
// Step 2: the request itself (anonymous: the link is the proof of the mailbox).
// ---------------------------------------------------------------------------------------------------------------------------

/// <summary>What the page of the mailbox link may show before the request: which delay this browser would get.</summary>
/// <param name="TrustedBrowser">This browser (its own cookie) is trusted for the account: with the password the delay is short.</param>
/// <param name="PasswordRequired">The account has a password to prove the short delay with (an account without one always waits long).</param>
/// <param name="State">
/// <c>ask</c>: the link is new, nothing was requested yet. After the request the same link tells what became of it:
/// <c>pending</c> (<paramref name="Pending"/> has the deadline), <c>cancelled</c> or <c>disabled</c> (the delay ended, two-step
/// verification is off). <paramref name="TrustedBrowser"/> and <paramref name="PasswordRequired"/> matter only for <c>ask</c>.
/// </param>
/// <param name="MaskedEmail">The account address as "a•••@host" for the screens after the request; null for <c>ask</c>.</param>
public sealed record TwoFactorDisableCheckDto(
    bool TrustedBrowser,
    bool PasswordRequired,
    [property: AllowedValues(TwoFactorDisableCheckDto.Ask, TwoFactorDisableCheckDto.PendingState, TwoFactorDisableCheckDto.Cancelled,
        TwoFactorDisableCheckDto.Disabled)]
    string State = TwoFactorDisableCheckDto.Ask,
    TwoFactorDisablePendingDto? Pending = null,
    string? MaskedEmail = null)
{
    public const string Ask = "ask";
    public const string PendingState = "pending";
    public const string Cancelled = "cancelled";
    public const string Disabled = "disabled";
}

/// <summary>Step 2a: opening the page of the mailbox link. Read only: nothing is used up, no counter moves.</summary>
public sealed record ValidateTwoFactorDisable(string Token) : IQuery<TwoFactorDisableCheckDto>;

public sealed class ValidateTwoFactorDisableHandler(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IKnownBrowserRepository browsers,
    SessionService sessionService,
    IOptions<TwoFactorDisableConfiguration> options,
    TimeProvider timeProvider) : IQueryHandler<ValidateTwoFactorDisable, TwoFactorDisableCheckDto>
{
    public async Task<TwoFactorDisableCheckDto> HandleAsync(ValidateTwoFactorDisable query, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var link = TwoFactorDisableSecrets.IsToken(query.Token)
            ? await requests.PeekLinkByHashAsync(TwoFactorDisableSecrets.Hash(query.Token), cancellationToken)
            : null;
        if (link is not { Kind: TwoFactorDisableLinkKind.MailboxProof })
        {
            throw new InvalidAccountLinkException();
        }

        if (!link.IsUsableAt(now))
        {
            // A link that already started a request keeps telling what became of it (also after it stopped working).
            return await TwoFactorDisableRules.OutcomeAsync(link, requests, accounts, cancellationToken);
        }

        if (!options.Value.Enabled)
        {
            throw new TwoFactorDisableUnavailableException();
        }

        var user = await accounts.GetUntrackedAsync(link.UserId, cancellationToken) ?? throw new InvalidAccountLinkException();
        var trusted = sessionService.CurrentBrowserHash() is { } browserHash
                      && await browsers.IsTrustedAsync(user.Id, browserHash, now, cancellationToken);
        return new TwoFactorDisableCheckDto(trusted && user.HasPassword, user.HasPassword);
    }
}

/// <summary>
/// The mailbox link (and the password, when the account has one and the user knows it) starts the delay. Without a correct
/// password, or from a browser that is not trusted for the account, the long delay applies.
/// </summary>
public sealed record StartTwoFactorDisable(string Token, string? Password) : IQuery<TwoFactorDisableStatusDto>;

public sealed class StartTwoFactorDisableHandler(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IKnownBrowserRepository browsers,
    SessionService sessionService,
    SignInThrottle throttle,
    IPasswordManager passwords,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<TwoFactorDisableConfiguration> options,
    TimeProvider timeProvider,
    IRequestClient? client = null) : IQueryHandler<StartTwoFactorDisable, TwoFactorDisableStatusDto>
{
    public async Task<TwoFactorDisableStatusDto> HandleAsync(StartTwoFactorDisable command, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            throw new TwoFactorDisableUnavailableException();
        }

        if (!TwoFactorDisableSecrets.IsToken(command.Token))
        {
            throw new InvalidAccountLinkException();
        }

        var hash = TwoFactorDisableSecrets.Hash(command.Token);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Read without a lock first: the password is checked outside the transaction (a wrong one counts and must not roll back).
        var link = await requests.PeekLinkByHashAsync(hash, cancellationToken);
        if (link is not { Kind: TwoFactorDisableLinkKind.MailboxProof } || !link.IsUsableAt(now))
        {
            throw new InvalidAccountLinkException();
        }

        var peek = await accounts.GetUntrackedAsync(link.UserId, cancellationToken) ?? throw new InvalidAccountLinkException();
        var passwordOk = false;
        if (peek.HasPassword && !string.IsNullOrEmpty(command.Password))
        {
            await VerifyPasswordAsync(peek, command.Password, cancellationToken);
            passwordOk = true;
        }

        // Short delay only for the password AND a browser that is trusted for the account: its own browser_id cookie.
        var trustedBrowser = false;
        if (passwordOk && sessionService.CurrentBrowserHash() is { } browserHash)
        {
            trustedBrowser = await browsers.IsTrustedAsync(peek.Id, browserHash, now, cancellationToken);
        }

        TwoFactorDisablePendingDto? result = null;
        string? maskedEmail = null;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var user = await accounts.GetForUpdateLockedAsync(link.UserId, ct) ?? throw new InvalidAccountLinkException();
            maskedEmail = EmailMask.Mask(user.Email);
            var tracked = await requests.GetLinkAsync(link.Id, ct);
            if (tracked is not { Kind: TwoFactorDisableLinkKind.MailboxProof } || !tracked.IsUsableAt(now)
                || !TwoFactorDisableRules.CanRequest(user, now))
            {
                throw new InvalidAccountLinkException();
            }

            // The password changed after it was checked: it has to be checked again, nothing is decided on the old state.
            if (passwordOk && user.AccessStamp != peek.AccessStamp)
            {
                throw new InvalidAccountLinkException();
            }

            // A request that is already waiting stays exactly as it was: the same deadline, no second mail.
            if (await requests.GetPendingAsync(user.Id, ct) is { } existing)
            {
                tracked.MarkUsed(now);
                tracked.AttachRequest(existing.Id);
                await unitOfWork.SaveChangesAsync(ct);
                result = TwoFactorDisableRules.ToDto(existing);
                return;
            }

            await EnsureAllowedAsync(user.Id, now, settings, ct);

            var mode = passwordOk && trustedBrowser ? TwoFactorDisableMode.Trusted : TwoFactorDisableMode.Untrusted;
            var delay = mode == TwoFactorDisableMode.Trusted ? settings.TrustedDelay : settings.UntrustedDelay;
            var request = new TwoFactorDisableRequest(user.Id, mode, delay, now);
            var notMe = new TwoFactorDisableLink(Guid.CreateVersion7(), user.Id, TwoFactorDisableLinkKind.NotMe, request.Id, now);
            requests.Add(request);
            requests.Add(notMe);
            tracked.MarkUsed(now);
            tracked.AttachRequest(request.Id);

            // The request and its "started" mail are written by the same save: both or neither (the outbox).
            var (browser, os) = TwoFactorDisableRules.BrowserOf(client);
            await publisher.PublishAsync(
                new AccountNoticeEmail(notMe.Id, user.Email, AccountNoticeKind.TwoFactorDisableStarted,
                    Date: request.DeadlineAt, Language: TwoFactorDisableRules.Language(user), Browser: browser, Os: os, UserId: user.Id),
                notMe.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);
            result = TwoFactorDisableRules.ToDto(request);
        }, cancellationToken);

        return new TwoFactorDisableStatusDto(result, maskedEmail);
    }

    /// <summary>P2: a new request waits 24 hours after a cancelled one, and there are at most three in 30 days.</summary>
    private async Task EnsureAllowedAsync(Guid userId, DateTime now, TwoFactorDisableConfiguration settings, CancellationToken ct)
    {
        if (await requests.LastCancelledAtAsync(userId, ct) is { } cancelled && now - cancelled < settings.CooldownAfterCancel)
        {
            throw new TwoFactorDisableCooldownException(cancelled + settings.CooldownAfterCancel - now);
        }

        var recent = await requests.CreatedSinceAsync(userId, now - settings.Window, ct);
        if (recent.Count >= settings.MaxRequestsInWindow)
        {
            throw new TwoFactorDisableCooldownException(recent[recent.Count - settings.MaxRequestsInWindow] + settings.Window - now);
        }
    }

    private async Task VerifyPasswordAsync(_Identity user, string password, CancellationToken cancellationToken)
    {
        // Same counter as the confirming dialogs of the settings: the form cannot be used to guess a password.
        var attempt = await throttle.ReserveAsync(SignInCounter.Settings, user.Email, cancellationToken);
        if (passwords.Verify(password, user.Password) is PasswordVerification.Failed)
        {
            throttle.ThrowIfLocked(attempt);
            throw new InvalidPasswordException();
        }

        await throttle.ReleaseAsync(attempt, clearEarlier: false, cancellationToken);
    }
}

// ---------------------------------------------------------------------------------------------------------------------------
// Banner and cancel (signed in).
// ---------------------------------------------------------------------------------------------------------------------------

public sealed record GetTwoFactorDisable(Guid UserId) : IQuery<TwoFactorDisableStatusDto>;

public sealed class GetTwoFactorDisableHandler(ITwoFactorDisableRepository requests)
    : IQueryHandler<GetTwoFactorDisable, TwoFactorDisableStatusDto>
{
    public async Task<TwoFactorDisableStatusDto> HandleAsync(GetTwoFactorDisable query, CancellationToken cancellationToken) =>
        new(await requests.PeekPendingAsync(query.UserId, cancellationToken) is { } pending ? TwoFactorDisableRules.ToDto(pending) : null);
}

/// <summary>
/// "Anuluj prośbę" on the page after the request (anonymous): the mailbox link that started the request cancels it while it waits.
/// The answer is what became of it (<c>cancelled</c>; <c>disabled</c> when the delay ended first). Cancelling only keeps
/// two-step verification on, so the link may do it for as long as its row exists. The owner gets a confirmation e-mail.
/// </summary>
public sealed record CancelTwoFactorDisableByLink(string Token) : IQuery<TwoFactorDisableCheckDto>;

public sealed class CancelTwoFactorDisableByLinkHandler(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IQueryHandler<CancelTwoFactorDisableByLink, TwoFactorDisableCheckDto>
{
    public async Task<TwoFactorDisableCheckDto> HandleAsync(CancelTwoFactorDisableByLink query, CancellationToken cancellationToken)
    {
        var link = TwoFactorDisableSecrets.IsToken(query.Token)
            ? await requests.PeekLinkByHashAsync(TwoFactorDisableSecrets.Hash(query.Token), cancellationToken)
            : null;
        if (link is not { Kind: TwoFactorDisableLinkKind.MailboxProof, UsedAt: not null, RequestId: not null })
        {
            throw new InvalidAccountLinkException();
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // The account row is locked first, like every writer: a request being executed now is either done or sees the cancel.
            var user = await accounts.GetForUpdateLockedAsync(link.UserId, ct) ?? throw new InvalidAccountLinkException();
            if (await requests.GetAsync(link.RequestId.Value, ct) is not { IsPending: true } request || request.UserId != user.Id)
            {
                return;
            }

            request.Cancel(TwoFactorDisableRequest.Reasons.User, now);
            await TwoFactorDisableRules.QueueNoticeWithNotMeAsync(requests, publisher, user, AccountNoticeKind.TwoFactorDisableCancelled,
                now, null, null, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await TwoFactorDisableRules.OutcomeAsync(link, requests, accounts, cancellationToken);
    }
}

/// <summary>The signed-in user cancels their own request; nothing waiting is not an error.</summary>
public sealed record CancelTwoFactorDisable(Guid UserId) : ICommand;

public sealed class CancelTwoFactorDisableHandler(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CancelTwoFactorDisable>
{
    public Task HandleAsync(CancelTwoFactorDisable command, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // The account row is locked first, so a request being executed at this moment is either done or sees the cancel.
            if (await accounts.GetForUpdateLockedAsync(command.UserId, ct) is null)
            {
                throw new UserNotFoundException();
            }

            await requests.CancelPendingAsync(command.UserId, TwoFactorDisableRequest.Reasons.User, timeProvider.GetUtcNow().UtcDateTime, ct);
        }, cancellationToken);
}

// ---------------------------------------------------------------------------------------------------------------------------
// Links of the mails (asked by Mailer when it sends).
// ---------------------------------------------------------------------------------------------------------------------------

/// <summary>Mailer's request for the link of the mail with this id; null when the mail must not be sent.</summary>
public sealed record IssueTwoFactorDisableLink(Guid LinkId) : IQuery<TwoFactorDisableLinkDelivery?>;

/// <summary>The private delivery response, used only in memory by Identity and Mailer.</summary>
public sealed class TwoFactorDisableLinkDelivery(string url, string email, string language, DateTime expiresAt)
{
    public string Url { get; } = url;
    public string Email { get; } = email;
    public string Language { get; } = language;
    public DateTime ExpiresAt { get; } = expiresAt;
}

public sealed class IssueTwoFactorDisableLinkHandler(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork,
    IOptions<TwoFactorDisableConfiguration> options,
    IOptions<AccountLinksConfiguration> links,
    TimeProvider timeProvider) : IQueryHandler<IssueTwoFactorDisableLink, TwoFactorDisableLinkDelivery?>
{
    /// <summary>Mailer may ask for a mailbox-proof link only this long after the request was made.</summary>
    public static readonly TimeSpan ProofIssueWindow = TimeSpan.FromMinutes(30);

    public async Task<TwoFactorDisableLinkDelivery?> HandleAsync(IssueTwoFactorDisableLink query, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        TwoFactorDisableLinkDelivery? result = null;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var link = await requests.GetLinkAsync(query.LinkId, ct);
            if (link is null || link.UsedAt is not null)
            {
                return;
            }

            var user = await accounts.GetForUpdateLockedAsync(link.UserId, ct);
            if (user is null)
            {
                return;
            }

            string page;
            TimeSpan lifetime;
            if (link.Kind == TwoFactorDisableLinkKind.MailboxProof)
            {
                if (!settings.Enabled || !TwoFactorDisableRules.CanRequest(user, now) || now - link.CreatedAt > ProofIssueWindow
                    || await requests.PeekPendingAsync(user.Id, ct) is not null)
                {
                    return;
                }

                page = links.Value.DisableTwoFactorUrl;
                lifetime = settings.ProofLifetime;
            }
            else if (link.Kind == TwoFactorDisableLinkKind.NotMeChange)
            {
                // "To nie ja" of "Hasło zmienione" / "Weryfikacja dwuetapowa wyłączona": the change is done, the link only secures.
                page = links.Value.NotMeUrl;
                lifetime = settings.NotMeLifetime;
            }
            else if (link.RequestId is null)
            {
                // "To nie ja" of the "Google połączone" mail: only while that very connection still exists.
                if (user.GoogleSubject is null || user.GoogleLinkedAt is not { } linkedAt
                    || Math.Abs((linkedAt - link.CreatedAt).TotalSeconds) > 1)
                {
                    return;
                }

                page = links.Value.NotMeUrl;
                lifetime = settings.NotMeLifetime;
            }
            else
            {
                // "To nie ja" belongs to a request that still waits; a mail for a cancelled or finished one is not sent.
                var request = link.RequestId is { } id ? await requests.GetAsync(id, ct) : null;
                if (request is not { IsPending: true } || !TwoFactorDisableRules.CanRequest(user, now))
                {
                    return;
                }

                page = links.Value.NotMeUrl;
                lifetime = settings.NotMeLifetime;
            }

            if (string.IsNullOrWhiteSpace(page))
            {
                return;
            }

            var token = TwoFactorDisableSecrets.NewToken();
            link.Issue(TwoFactorDisableSecrets.Hash(token), now, lifetime);
            await unitOfWork.SaveChangesAsync(ct);
            result = new TwoFactorDisableLinkDelivery($"{page}#token={token}", user.Email, TwoFactorDisableRules.Language(user), link.ExpiresAt!.Value);
        }, cancellationToken);
        return result;
    }
}
