using System.Net.Mail;
using System.Security.Cryptography;
using Identity.Application.Account;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

public sealed record GoogleProfile(string Subject, string Email);

/// <summary>
/// How a Google sign-in ended: signed in, or "Aktywuj konto" with this ticket (D-U8), or the second step is needed
/// (<see cref="TwoFactorChallenge"/>, KON-R01), or failed.
/// </summary>
public sealed record GoogleSignInResult(bool Success, string? Reactivation = null, string? TwoFactorChallenge = null,
    GoogleLinkTicket? Link = null)
{
    public static readonly GoogleSignInResult Failed = new(false);
    public static readonly GoogleSignInResult SignedIn = new(true);
}

/// <summary>
/// The verified Google address already belongs to an account that is not connected to Google: the browser gets this request
/// (its id and secret go into a cookie) and the owner confirms in the usual way before anything is connected.
/// </summary>
public sealed record GoogleLinkTicket(Guid RequestId, string Secret);

public sealed class GoogleAccountSignIn(
    IGoogleAccountRepository googleAccounts,
    IUserIdentityRepository users,
    IRoleRepository roles,
    IGoogleLinkRepository linkRequests,
    IPasswordManager passwords,
    IRequestLanguage language,
    IOptions<TermsConfiguration> terms,
    SignInFlow flow,
    TimeProvider clock)
{
    public async Task<GoogleSignInResult> CompleteAsync(GoogleProfile profile, Guid? linkUser, bool acceptTerms,
        CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(profile.Email);
        if (profile.Subject.Length is 0 or > 255 || email.Length > 254
            || !MailAddress.TryCreate(email, out var address) || address.Address != email)
        {
            return GoogleSignInResult.Failed;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (linkUser is Guid userId)
        {
            // The signed-in user proves both accounts, so the Google address may differ from the account's e-mail.
            var existing = await users.GetSessionUserAsync(userId, cancellationToken);
            return existing is { IsEmailConfirmed: true } && !existing.IsBlockedAt(now)
                && await googleAccounts.LinkAsync(userId, profile.Subject, email, now, cancellationToken)
                ? GoogleSignInResult.SignedIn
                : GoogleSignInResult.Failed;
        }

        var user = await googleAccounts.FindAsync(profile.Subject, cancellationToken);
        if (user is null && await users.GetByEmailAsync(email, cancellationToken) is { } owner)
        {
            // Never merged by the address alone: the owner has to sign in first (docs/ARCHITECTURE.md § 3.2 D-U6).
            return await RequestLinkAsync(owner, profile.Subject, email, now, cancellationToken);
        }

        if (user is null && acceptTerms)
        {
            var role = await roles.GetDefaultRoleAsync(cancellationToken);
            var newUser = new _Identity(email, passwords.Secure(Convert.ToHexString(RandomNumberGenerator.GetBytes(32))),
                role.Id, terms.Value.CurrentVersion, now);
            newUser.LinkGoogle(profile.Subject, email, now);
            // A random password the user does not know (D-U1): "Ustaw hasło" in the settings sends a link.
            newUser.MarkPasswordUnknown();
            newUser.ConfirmEmail(now);
            newUser.SetPreferences(UserPreferences.CreateDefault(newUser.Id, language.Get(), now));
            try
            {
                await users.AddAsync(newUser, cancellationToken);
            }
            catch (UserAlreadyExistsException)
            {
                // A concurrent Google sign-up may have finished, or the address belongs to an existing account.
            }

            user = await googleAccounts.FindAsync(profile.Subject, cancellationToken);
        }

        if (user is null || !user.IsEmailConfirmed || user.IsBlockedAt(now))
        {
            return GoogleSignInResult.Failed;
        }

        // An account with two-step verification gets a short-lived challenge, never a session, until the code is given (KON-R01).
        // A Google session lasts as long as "Zapamiętaj mnie" (30 days).
        var outcome = await flow.ContinueAsync(user, rememberMe: true, SessionMethod.Google, skipTwoFactor: false, cancellationToken);
        return outcome.User is not null
            ? GoogleSignInResult.SignedIn
            : new GoogleSignInResult(false, outcome.Step?.Reactivation, outcome.Step?.Challenge);
    }

    private async Task<GoogleSignInResult> RequestLinkAsync(_Identity owner, string subject, string email, DateTime now,
        CancellationToken cancellationToken)
    {
        // An account of another Google id, a blocked, unconfirmed, deactivated or deleted one gets the same plain failure.
        if (!owner.IsEmailConfirmed || owner.IsBlockedAt(now) || owner.GoogleSubject is not null || owner.IsDeactivated || owner.IsDeleted)
        {
            return GoogleSignInResult.Failed;
        }

        var secret = GoogleLinkSecrets.NewSecret();
        var request = new GoogleLinkRequest(owner.Id, subject, email, GoogleLinkSecrets.Hash(secret), now);
        await linkRequests.AddAsync(request, now, cancellationToken);
        return new GoogleSignInResult(false, Link: new GoogleLinkTicket(request.Id, secret));
    }

}
