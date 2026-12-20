using System.Security.Cryptography;
using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Logging;
using Shared.Core.Abstractions;
using Shared.Core.Access;

namespace Identity.Application.Account;

/// <summary>What the "To nie ja" page may show before the click: until when the link works.</summary>
public sealed record TwoFactorDisableNotMeDto(DateTime ExpiresAt);

/// <summary>
/// "To nie ja", step 1: opening the page of the link. Read only: nothing is used up or changed (a mail scanner or a preview
/// may open the link), the answer is the same for every well-formed link that works.
/// </summary>
public sealed record ValidateTwoFactorDisableNotMe(string Token) : IQuery<TwoFactorDisableNotMeDto>;

public sealed class ValidateTwoFactorDisableNotMeHandler(ITwoFactorDisableRepository requests, TimeProvider timeProvider)
    : IQueryHandler<ValidateTwoFactorDisableNotMe, TwoFactorDisableNotMeDto>
{
    public async Task<TwoFactorDisableNotMeDto> HandleAsync(ValidateTwoFactorDisableNotMe query, CancellationToken cancellationToken)
    {
        var link = TwoFactorDisableSecrets.IsToken(query.Token)
            ? await requests.PeekLinkByHashAsync(TwoFactorDisableSecrets.Hash(query.Token), cancellationToken)
            : null;
        if (link is not { Kind: TwoFactorDisableLinkKind.NotMe or TwoFactorDisableLinkKind.NotMeChange } || !link.IsUsableAt(timeProvider.GetUtcNow().UtcDateTime))
        {
            throw new InvalidAccountLinkException();
        }

        return new TwoFactorDisableNotMeDto(link.ExpiresAt!.Value);
    }
}

/// <summary>"To nie ja", step 2: the click on the button of the page. Anonymous; the link is the proof.</summary>
public sealed record ConfirmTwoFactorDisableNotMe(string Token) : ICommand;

/// <summary>
/// Cancels a waiting request and secures the account: disconnects Google when it was connected within the last
/// <see cref="GoogleRecentWindow"/>, ends every session, withdraws every trusted browser and forces a new password (a random
/// one nobody knows replaces it; a "set password" link is sent). Works only once and for 7 days after its mail was sent, and
/// does not depend on the account's security stamp, so it keeps working after a password change.
/// </summary>
public sealed class ConfirmTwoFactorDisableNotMeHandler(
    ITwoFactorDisableRepository requests,
    IAccountRepository accounts,
    IUserSessionRepository sessions,
    IPasswordManager passwords,
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ConfirmTwoFactorDisableNotMeHandler> logger) : ICommandHandler<ConfirmTwoFactorDisableNotMe>
{
    /// <summary>A Google account connected within this time before the click is disconnected (it may be the intruder's).</summary>
    public static readonly TimeSpan GoogleRecentWindow = TimeSpan.FromDays(7);

    public async Task HandleAsync(ConfirmTwoFactorDisableNotMe command, CancellationToken cancellationToken)
    {
        if (!TwoFactorDisableSecrets.IsToken(command.Token))
        {
            throw new InvalidAccountLinkException();
        }

        var hash = TwoFactorDisableSecrets.Hash(command.Token);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var peek = await requests.PeekLinkByHashAsync(hash, cancellationToken);
        if (peek is not { Kind: TwoFactorDisableLinkKind.NotMe or TwoFactorDisableLinkKind.NotMeChange } || !peek.IsUsableAt(now))
        {
            throw new InvalidAccountLinkException();
        }

        var cancelled = false;
        var googleRemoved = false;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // Locked first, like every writer of the account; the link is read again under the lock: a second click waits here.
            var user = await accounts.GetForUpdateLockedAsync(peek.UserId, ct) ?? throw new InvalidAccountLinkException();
            var link = await requests.GetLinkAsync(peek.Id, ct);
            if (link is not { Kind: TwoFactorDisableLinkKind.NotMe or TwoFactorDisableLinkKind.NotMeChange } || !link.IsUsableAt(now))
            {
                throw new InvalidAccountLinkException();
            }

            link.MarkUsed(now);
            cancelled = await requests.CancelPendingAsync(user.Id, TwoFactorDisableRequest.Reasons.NotMe, now, ct);

            if (user.GoogleSubject is not null && user.GoogleLinkedAt is { } linkedAt && now - linkedAt <= GoogleRecentWindow)
            {
                user.UnlinkGoogle(now);
                googleRemoved = true;
            }

            // A password nobody knows, so whoever has the old one is locked out; the owner sets a new one with the link below.
            user.SetPassword(passwords.Secure(Convert.ToHexString(RandomNumberGenerator.GetBytes(32))), now);
            user.MarkPasswordUnknown();
            await publisher.PublishAsync(new SendAccountEmail(Guid.CreateVersion7(), user.Id, AccountEmailKind.SetPassword), ct);
            await publisher.PublishAsync(new UserAccessChanged(user.Id, user.AccessStamp, user.AccessChangedAt ?? now), ct);
            await unitOfWork.SaveChangesAsync(ct);

            await sessions.RevokeAllAsync(user.Id, null, null, now, ct);
            await sessions.ClearTrustAsync(user.Id, ct);
        }, cancellationToken);

        // Ids and outcome only: never the link, the address or a secret.
        logger.LogInformation("Two-step switch-off 'not me' link {LinkId} used: request cancelled {Cancelled}, Google removed {Google}",
            peek.Id, cancelled, googleRemoved);
    }
}
