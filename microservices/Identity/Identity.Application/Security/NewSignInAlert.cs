using System.Security.Cryptography;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Mailer.Contracts;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>
/// The "new sign-in" e-mail (docs/ARCHITECTURE.md § 3.2 D-U10): sent when a session starts from a browser the account
/// has not signed in from before. It is queued on the session's own database context, so it is saved (or lost)
/// together with the session and the <see cref="KnownBrowser"/> row, and delivered later through the outbox: a Mailer
/// outage delays the e-mail and never the sign-in.
/// </summary>
/// <remarks>
/// Deliberately independent of <c>EmailNotifications</c> and of unsubscribing: it is a security notice. The address
/// is always the one stored in the database, never anything from the request.
/// </remarks>
public sealed class NewSignInAlert(
    IMessagePublisher publisher,
    IOptions<AccountLinksConfiguration> links)
{
    /// <summary>Queues the security e-mail for a verified owner when the session registers a new browser.</summary>
    public Task QueueAsync(_Identity user, UserSession session, CancellationToken cancellationToken)
    {
        if (!user.IsEmailConfirmed)
        {
            return Task.CompletedTask;
        }

        var configuration = links.Value;
        // A stable mail identifier per session family keeps the session identifier out of the e-mail header.
        var purpose = "new-sign-in"u8;
        Span<byte> idInput = stackalloc byte[purpose.Length + 16];
        purpose.CopyTo(idInput);
        session.Id.TryWriteBytes(idInput[purpose.Length..]);
        var alertId = new Guid(SHA256.HashData(idInput).AsSpan(0, 16));

        return publisher.PublishAsync(new AccountNoticeEmail(
            alertId,
            user.Email,
            user.Name,
            AccountNoticeKind.NewSignIn,
            Language: PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
            ActionUrl: configuration.SessionsUrl,
            Date: session.CreatedAt,
            SecurityUrl: string.IsNullOrWhiteSpace(configuration.ForgotPasswordUrl)
                ? new Uri(new Uri(configuration.SessionsUrl), "/forgot-password").AbsoluteUri
                : configuration.ForgotPasswordUrl,
            Browser: NullIfEmpty(session.Browser),
            Os: NullIfEmpty(session.Os)),
            cancellationToken);
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
