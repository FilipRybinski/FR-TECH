using ActionTokens.Contracts;
using Identity.Application.Messages;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;

namespace Identity.Application.Services;

/// <summary>What happened to a <see cref="SendAccountEmail"/> request.</summary>
public enum AccountEmailOutcome
{
    /// <summary>Token issued and the e-mail handed to Mailer (through the outbox).</summary>
    Sent,

    /// <summary>The account was deleted in the meantime.</summary>
    UserGone,

    /// <summary>A confirmation e-mail for an address that is already confirmed.</summary>
    NotNeeded,

    /// <summary>Another request got a token too recently (cooldown); its e-mail is the one that counts.</summary>
    Throttled,
}

/// <summary>
/// Sends an account e-mail in the background: issues the action token and publishes the e-mail for Mailer.
/// Runs in a queue consumer, so a failure of ActionTokens or RabbitMQ is retried there; issuing with the
/// message id lets a retry replace the token of the failed attempt instead of hitting the cooldown.
/// </summary>
public interface IAccountEmails
{
    Task<AccountEmailOutcome> SendAsync(SendAccountEmail message, CancellationToken cancellationToken);
}

internal sealed class AccountEmails(
    IUserIdentityRepository users,
    IActionTokensClient actionTokens,
    IMessagePublisher publisher,
    IOptions<AccountLinksConfiguration> links) : IAccountEmails
{
    public async Task<AccountEmailOutcome> SendAsync(SendAccountEmail message, CancellationToken cancellationToken)
    {
        var userId = message.UserId;
        if (userId == Guid.Empty && message.Email is { } requestedAddress)
        {
            // A request made for an address, not for an account: whether it has one is decided here, where nobody waits.
            userId = (await users.GetByEmailAsync(_Identity.NormalizeEmail(requestedAddress), cancellationToken))?.Id ?? Guid.Empty;
        }

        var recipient = userId == Guid.Empty ? null : await users.GetEmailRecipientAsync(userId, cancellationToken);
        if (recipient is null) return AccountEmailOutcome.UserGone;
        if (message.Kind == AccountEmailKind.Confirmation && recipient.IsEmailConfirmed) return AccountEmailOutcome.NotNeeded;
        // Cancelled before the queue got to it.
        if (message.Kind == AccountEmailKind.EmailChange && recipient.PendingEmail is null) return AccountEmailOutcome.NotNeeded;

        // A reset link is bound to the account stamp and only works for a confirmed account: an unconfirmed one is claimed
        // through the mailbox sign-up, never through a password link.
        var resetLike = message.Kind is AccountEmailKind.PasswordReset or AccountEmailKind.SetPassword;
        if (resetLike && !recipient.IsEmailConfirmed) return AccountEmailOutcome.NotNeeded;

        var purpose = message.Kind switch
        {
            AccountEmailKind.Confirmation => ActionTokenPurpose.EmailConfirmation,
            // The "set password" link opens the reset page with a reset token (D-U1): only the e-mail differs.
            AccountEmailKind.PasswordReset or AccountEmailKind.SetPassword => ActionTokenPurpose.PasswordReset,
            AccountEmailKind.EmailChange => ActionTokenPurpose.EmailChange,
            AccountEmailKind.AccountDeactivation => ActionTokenPurpose.AccountDeactivation,
            AccountEmailKind.AccountDeletion => ActionTokenPurpose.AccountDeletion,
            _ => throw new ArgumentOutOfRangeException(nameof(message), message.Kind, "Unknown account e-mail kind"),
        };

        var token = await actionTokens.IssueAsync(purpose, recipient.Id, message.Id,
            resetLike ? recipient.AccessStamp : null, cancellationToken);
        if (token is null) return AccountEmailOutcome.Throttled;

        // Published with its concrete type (MassTransit routes by type). The e-mail id is the request id,
        // so Mailer sees a retried publish as the same e-mail.
        if (message.Kind is AccountEmailKind.SetPassword or AccountEmailKind.EmailChange
            or AccountEmailKind.AccountDeactivation or AccountEmailKind.AccountDeletion)
        {
            var (kind, page, address, detail) = message.Kind switch
            {
                AccountEmailKind.SetPassword => (AccountNoticeKind.PasswordSetLink, links.Value.ResetPasswordUrl, recipient.Email, null),
                AccountEmailKind.EmailChange => (AccountNoticeKind.EmailChangeConfirm, links.Value.ConfirmEmailChangeUrl,
                    recipient.PendingEmail!, null),
                AccountEmailKind.AccountDeactivation => (AccountNoticeKind.AccountActionConfirm, links.Value.ConfirmAccountActionUrl,
                    recipient.Email, "deactivate"),
                _ => (AccountNoticeKind.AccountActionConfirm, links.Value.ConfirmAccountActionUrl, recipient.Email, (string?)"delete"),
            };
            await publisher.PublishAsync(
                new AccountNoticeEmail(message.Id, address, kind, Language: recipient.Language,
                    ActionUrl: BuildLink(page, token.Token), ValidFor: token.Lifetime, Detail: detail),
                cancellationToken);
        }
        else if (message.Kind == AccountEmailKind.Confirmation)
        {
            await publisher.PublishAsync(
                new ConfirmationEmail(
                    message.Id,
                    recipient.Email,
                    BuildLink(links.Value.ConfirmEmailUrl, token.Token),
                    token.Lifetime,
                    Language: recipient.Language),
                cancellationToken);
        }
        else
        {
            await publisher.PublishAsync(
                new ResetPasswordEmail(
                    message.Id,
                    recipient.Email,
                    BuildLink(links.Value.ResetPasswordUrl, token.Token),
                    token.Lifetime,
                    Language: recipient.Language),
                cancellationToken);
        }

        return AccountEmailOutcome.Sent;
    }

    internal static string BuildLink(string pageUrl, string token)
    {
        var separator = pageUrl.Contains('?') ? '&' : '?';
        return $"{pageUrl}{separator}token={Uri.EscapeDataString(token)}";
    }
}
