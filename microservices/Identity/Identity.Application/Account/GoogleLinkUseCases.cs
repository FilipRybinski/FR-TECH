using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>The secret of a request to connect Google: 32 random bytes, only the purpose-prefixed SHA-256 is stored.</summary>
public static class GoogleLinkSecrets
{
    public static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes("google-link:" + secret));

    public static bool Matches(GoogleLinkRequest request, string secret) =>
        CryptographicOperations.FixedTimeEquals(request.SecretHash, Hash(secret));
}

/// <summary>What the page of a pending connection may show: nothing is revealed without the secret of the browser's cookie.</summary>
/// <param name="State"><c>ready</c>, <c>expired</c> (more than 10 minutes) or <c>unavailable</c> (no request here, or used).</param>
/// <param name="Email">The address of the account and of the Google account (<c>ready</c> only).</param>
/// <param name="HasPassword">Whether the account can confirm with a password (<c>ready</c> only).</param>
public sealed record GoogleLinkDto(string State, string? Email, bool? HasPassword)
{
    public const string Ready = "ready";
    public const string Expired = "expired";
    public const string Unavailable = "unavailable";
}

public sealed record GetGoogleLink(Guid? RequestId, string? Secret) : IQuery<GoogleLinkDto>;

public sealed class GetGoogleLinkHandler(IGoogleLinkRepository links, IAccountRepository accounts, TimeProvider timeProvider)
    : IQueryHandler<GetGoogleLink, GoogleLinkDto>
{
    public async Task<GoogleLinkDto> HandleAsync(GetGoogleLink query, CancellationToken cancellationToken)
    {
        var unavailable = new GoogleLinkDto(GoogleLinkDto.Unavailable, null, null);
        if (query.RequestId is not { } id || string.IsNullOrEmpty(query.Secret)
            || await links.GetAsync(id, cancellationToken) is not { } request || !GoogleLinkSecrets.Matches(request, query.Secret)
            || request.UsedAt is not null)
        {
            return unavailable;
        }

        if (request.IsExpiredAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            return new GoogleLinkDto(GoogleLinkDto.Expired, null, null);
        }

        var user = await accounts.GetUntrackedAsync(request.UserId, cancellationToken);
        return user is { IsEmailConfirmed: true, GoogleSubject: null }
            ? new GoogleLinkDto(GoogleLinkDto.Ready, request.Email, user.HasPassword)
            : unavailable;
    }
}

/// <summary>"Połącz z Google": the owner signed in the usual way (with the second step) after the Google sign-in started it.</summary>
public sealed record ConfirmGoogleLink(Guid UserId, Guid? RequestId, string? Secret) : ICommand;

/// <summary>
/// Connects the Google account of a pending request. The signed-in account must be the one that owns the address and its
/// session must have started after the request (so the sign-in, and the second step of an account that has one, came after the
/// Google sign-in, not before it). Works once; then a "Google połączone" e-mail with "To nie ja" is queued in the same save.
/// </summary>
public sealed class ConfirmGoogleLinkHandler(
    IGoogleLinkRepository links,
    IGoogleAccountRepository googleAccounts,
    IAccountRepository accounts,
    ITwoFactorDisableRepository notMeLinks,
    IUserSessionRepository sessions,
    SessionService sessionService,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<ConfirmGoogleLink>
{
    public async Task HandleAsync(ConfirmGoogleLink command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (command.RequestId is not { } id || string.IsNullOrEmpty(command.Secret)
            || await links.GetAsync(id, cancellationToken) is not { } request || !GoogleLinkSecrets.Matches(request, command.Secret)
            || request.UsedAt is not null || request.UserId != command.UserId)
        {
            throw new GoogleLinkUnavailableException();
        }

        if (request.IsExpiredAt(now))
        {
            throw new GoogleLinkExpiredException();
        }

        var sessionId = await sessionService.CurrentSessionIdAsync(cancellationToken);
        var session = sessionId is { } sid
            ? (await sessions.GetActiveAsync(command.UserId, now, cancellationToken)).FirstOrDefault(s => s.Id == sid)
            : null;
        if (session is null || session.CreatedAt < request.CreatedAt)
        {
            throw new GoogleLinkUnavailableException();
        }

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var user = await accounts.GetForUpdateLockedAsync(request.UserId, ct) ?? throw new GoogleLinkUnavailableException();
            if (!user.IsEmailConfirmed || user.IsBlockedAt(now) || user.GoogleSubject is not null
                || !await links.TryUseAsync(request.Id, now, ct)
                || !await googleAccounts.LinkAsync(user.Id, request.Subject, request.Email, now, ct))
            {
                throw new GoogleLinkUnavailableException();
            }

            // The "To nie ja" link works for 7 days and disconnects a Google account connected within that time.
            var notMe = new TwoFactorDisableLink(Guid.CreateVersion7(), user.Id, TwoFactorDisableLinkKind.NotMe, null, now);
            notMeLinks.Add(notMe);
            await publisher.PublishAsync(
                new AccountNoticeEmail(notMe.Id, user.Email, AccountNoticeKind.GoogleLinked, Language: TwoFactorDisableRules.Language(user),
                    Date: now, Detail: request.Email, Browser: session.Browser, Os: session.Os, UserId: user.Id),
                notMe.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);
    }
}

/// <summary>"Połącz z Google" from the settings: the Google account that came back from Google for the signed-in account.</summary>
public sealed record LinkGoogleFromSettings(Guid UserId, GoogleProfile Profile) : ICommand;

/// <summary>
/// Connects Google from the settings (docs/ARCHITECTURE.md § 3.2 D-U6, D-U12). The confirmation "Potwierdź, że to Ty" is checked
/// again here, on the locked row, at the moment of the write (the proof of 10 minutes may have run out while the person was at
/// Google). The connection, the "Google połączone" e-mail and its "To nie ja" link are one save, like in
/// <see cref="ConfirmGoogleLinkHandler"/>; any refusal rolls all of it back.
/// </summary>
/// <exception cref="ReauthExpiredException">The confirmation ran out.</exception>
/// <exception cref="ReauthRequiredException">There is none, or it no longer fits the account, the session or the stamp.</exception>
/// <exception cref="GoogleLinkUnavailableException">Anything else that makes the connection impossible.</exception>
public sealed class LinkGoogleFromSettingsHandler(
    IGoogleAccountRepository googleAccounts,
    IAccountRepository accounts,
    ITwoFactorDisableRepository notMeLinks,
    IUserSessionRepository sessions,
    SessionService sessionService,
    ReauthProofs proofs,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<LinkGoogleFromSettings>
{
    public async Task HandleAsync(LinkGoogleFromSettings command, CancellationToken cancellationToken)
    {
        if (command.Profile.Normalize() is not { } profile)
        {
            throw new GoogleLinkUnavailableException();
        }

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var user = await accounts.GetForUpdateLockedAsync(command.UserId, ct) ?? throw new GoogleLinkUnavailableException();
            if (!user.IsEmailConfirmed || user.IsBlockedAt(now) || user.IsDeactivated || user.IsDeleted)
            {
                throw new GoogleLinkUnavailableException();
            }

            await proofs.RequireAsync(user, ct);

            var sessionId = await sessionService.CurrentSessionIdAsync(ct);
            var session = sessionId is { } sid
                ? (await sessions.GetActiveAsync(user.Id, now, ct)).FirstOrDefault(s => s.Id == sid)
                : null;
            if (session is null)
            {
                throw new GoogleLinkUnavailableException();
            }

            if (user.GoogleSubject is not null)
            {
                // The same Google account again (a repeated return): nothing to write and nothing to send.
                if (user.GoogleSubject != profile.Subject)
                {
                    throw new GoogleLinkUnavailableException();
                }

                return;
            }

            if (!await googleAccounts.LinkAsync(user.Id, profile.Subject, profile.Email, now, ct))
            {
                throw new GoogleLinkUnavailableException();
            }

            var notMe = new TwoFactorDisableLink(Guid.CreateVersion7(), user.Id, TwoFactorDisableLinkKind.NotMe, null, now);
            notMeLinks.Add(notMe);
            await publisher.PublishAsync(
                new AccountNoticeEmail(notMe.Id, user.Email, AccountNoticeKind.GoogleLinked, Language: TwoFactorDisableRules.Language(user),
                    Date: now, Detail: profile.Email, Browser: session.Browser, Os: session.Os, UserId: user.Id),
                notMe.Id, ct);
            await unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);
    }
}

/// <summary>"Nie teraz": the request is used up; nothing is connected.</summary>
public sealed record DeclineGoogleLink(Guid? RequestId, string? Secret) : ICommand;

public sealed class DeclineGoogleLinkHandler(IGoogleLinkRepository links, TimeProvider timeProvider) : ICommandHandler<DeclineGoogleLink>
{
    public async Task HandleAsync(DeclineGoogleLink command, CancellationToken cancellationToken)
    {
        if (command.RequestId is { } id && !string.IsNullOrEmpty(command.Secret)
            && await links.GetAsync(id, cancellationToken) is { } request && GoogleLinkSecrets.Matches(request, command.Secret))
        {
            await links.TryUseAsync(request.Id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        }
    }
}
