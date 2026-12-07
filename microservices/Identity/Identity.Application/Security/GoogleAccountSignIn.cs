using System.Net.Mail;
using System.Security.Cryptography;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

public sealed record GoogleProfile(string Subject, string Email, string? FirstName, string? LastName);

public sealed class GoogleAccountSignIn(
    IGoogleAccountRepository googleAccounts,
    IUserIdentityRepository users,
    IRoleRepository roles,
    IPasswordManager passwords,
    IRequestLanguage language,
    IOptions<TermsConfiguration> terms,
    SessionService sessions,
    TimeProvider clock)
{
    public async Task<bool> CompleteAsync(GoogleProfile profile, Guid? linkUser, bool acceptTerms,
        CancellationToken cancellationToken)
    {
        var email = _Identity.NormalizeEmail(profile.Email);
        if (profile.Subject.Length is 0 or > 255 || email.Length > 254
            || !MailAddress.TryCreate(email, out var address) || address.Address != email)
        {
            return false;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (linkUser is Guid userId)
        {
            // The signed-in user proves both accounts, so the Google address may differ from the account's e-mail.
            var existing = await users.GetSessionUserAsync(userId, cancellationToken);
            return existing is { IsEmailConfirmed: true } && !existing.IsBlockedAt(now)
                && await googleAccounts.LinkAsync(userId, profile.Subject, cancellationToken);
        }

        var user = await googleAccounts.FindAsync(profile.Subject, cancellationToken);
        if (user is null && acceptTerms && await users.GetByEmailAsync(email, cancellationToken) is null)
        {
            var role = await roles.GetDefaultRoleAsync(cancellationToken);
            var newUser = new _Identity(email, passwords.Secure(Convert.ToHexString(RandomNumberGenerator.GetBytes(32))),
                LimitName(profile.FirstName, email.Split('@')[0]), LimitName(profile.LastName, ""), role.Id, terms.Value.CurrentVersion);
            newUser.SetGoogleSubject(profile.Subject);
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
            return false;
        }

        await users.SetLastSignInAsync(user.Id, now, cancellationToken);
        await sessions.StartAsync(user, rememberMe: false, cancellationToken);
        return true;
    }

    private static string LimitName(string? value, string fallback)
    {
        var name = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return name[..Math.Min(name.Length, 50)];
    }
}
