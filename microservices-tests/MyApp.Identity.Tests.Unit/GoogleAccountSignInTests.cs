using Identity.Application.Mapping;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Identity.Tests.Unit;

public sealed class GoogleAccountSignInTests
{
    private static readonly GoogleProfile Profile = new("google-sub", "anna@gmail.com");
    private readonly FakeTimeProvider _clock = new();
    private readonly FakeUserRepository _users = new();

    [Fact]
    public async Task An_existing_email_requires_explicit_linking_before_google_can_start_a_session()
    {
        var user = _users.AddUser(Profile.Email);
        var (signIn, sessions) = CreateSignIn();

        Assert.False((await signIn.CompleteAsync(Profile, null, true, default)).Success);
        Assert.Null(sessions.Cookies.RefreshToken);
        Assert.Null(user.GoogleSubject);

        Assert.True((await signIn.CompleteAsync(Profile, user.Id, false, default)).Success);
        Assert.Null(sessions.Cookies.RefreshToken);

        Assert.True((await signIn.CompleteAsync(Profile, null, false, default)).Success);
        Assert.NotNull(sessions.Cookies.RefreshToken);
        Assert.Single(_users.Users);
    }

    [Fact]
    public async Task A_signed_in_user_can_link_a_google_account_with_a_different_email()
    {
        var user = _users.AddUser("filip@admin.pl");
        var (signIn, sessions) = CreateSignIn();
        Assert.False(user.ToDto().GoogleLinked);

        Assert.True((await signIn.CompleteAsync(Profile, user.Id, false, default)).Success);
        Assert.Equal(Profile.Subject, user.GoogleSubject);
        Assert.True(user.ToDto().GoogleLinked);
        Assert.Equal("filip@admin.pl", user.Email);
        Assert.Null(sessions.Cookies.RefreshToken);
        Assert.Empty(sessions.Publisher.Published.OfType<AccountNoticeEmail>());

        Assert.True((await signIn.CompleteAsync(Profile, null, false, default)).Success);
        Assert.NotNull(sessions.Cookies.RefreshToken);
        var alert = Assert.Single(sessions.Publisher.Published.OfType<AccountNoticeEmail>());
        Assert.Equal((AccountNoticeKind.NewSignIn, user.Email), (alert.Kind, alert.Email));
        Assert.Single(_users.Users);
    }

    [Fact]
    public async Task A_new_google_account_requires_consent_and_can_sign_in_after_its_email_claim_changes()
    {
        var (signIn, sessions) = CreateSignIn();

        Assert.False((await signIn.CompleteAsync(Profile, null, false, default)).Success);
        Assert.Empty(_users.Users);

        Assert.True((await signIn.CompleteAsync(Profile, null, true, default)).Success);
        var user = Assert.Single(_users.Users);
        Assert.Equal(Profile.Subject, user.GoogleSubject);
        Assert.True(user.IsEmailConfirmed);
        Assert.NotNull(user.Preferences);
        Assert.NotNull(user.TermsVersion);

        Assert.True((await signIn.CompleteAsync(Profile with { Email = "new@gmail.com" }, null, false, default)).Success);
        Assert.Equal(2, sessions.RefreshTokens.Tokens.Count);
        Assert.Single(_users.Users);

        user.Block(null, null, false, Guid.NewGuid(), _clock.GetUtcNow().UtcDateTime);
        Assert.False((await signIn.CompleteAsync(Profile, null, false, default)).Success);
        Assert.Equal(2, sessions.RefreshTokens.Tokens.Count);
    }

    private (_Identity User, string Recovery) AddTwoFactorGoogleUser()
    {
        var user = _users.AddUser(Profile.Email);
        var now = _clock.GetUtcNow().UtcDateTime;
        var recovery = RecoveryCodes.Generate()[0];
        user.LinkGoogle(Profile.Subject, Profile.Email);
        user.StartTwoFactorSetup("fixture", now);
        user.EnableTwoFactor(0, [RecoveryCodes.Hash(recovery)], now);
        return (user, recovery);
    }

    [Fact]
    public async Task Google_on_a_two_factor_account_gives_a_challenge_and_no_session_until_the_code()
    {
        var (user, recovery) = AddTwoFactorGoogleUser();
        var (signIn, sessions) = CreateSignIn();

        var result = await signIn.CompleteAsync(Profile, null, false, default);

        Assert.False(result.Success);
        Assert.NotNull(result.TwoFactorChallenge);
        Assert.Null(sessions.Cookies.RefreshToken);
        Assert.Empty(sessions.RefreshTokens.Tokens);

        var second = new SignInTwoFactorHandler(sessions.Tickets, sessions.Accounts, new TwoFactorCodes(null!, _clock),
            sessions.Throttle, sessions.Flow, sessions.UnitOfWork, _clock);
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            second.HandleAsync(new SignInTwoFactor(result.TwoFactorChallenge, null, RecoveryCodes.Generate()[1]), default));
        Assert.Null(sessions.Cookies.RefreshToken);

        var outcome = await second.HandleAsync(new SignInTwoFactor(result.TwoFactorChallenge, null, recovery), default);

        Assert.Equal(user.Id, outcome.User!.Id);
        var token = Assert.Single(sessions.RefreshTokens.Tokens);
        // "Zapamiętaj mnie": a Google session is not the short one.
        Assert.True(token.ExpiresAt - _clock.GetUtcNow().UtcDateTime > TimeSpan.FromDays(20));
    }

    [Fact]
    public async Task Google_on_an_account_without_two_factor_still_signs_in_at_once()
    {
        _users.AddUser(Profile.Email).LinkGoogle(Profile.Subject, Profile.Email);
        var (signIn, sessions) = CreateSignIn();

        var result = await signIn.CompleteAsync(Profile, null, false, default);

        Assert.True(result.Success);
        Assert.Null(result.TwoFactorChallenge);
        Assert.NotNull(sessions.Cookies.RefreshToken);
    }

    [Fact]
    public async Task A_deactivated_two_factor_account_is_not_reactivated_before_the_code()
    {
        var (user, recovery) = AddTwoFactorGoogleUser();
        user.Deactivate(_clock.GetUtcNow().UtcDateTime);
        var (signIn, sessions) = CreateSignIn();

        var result = await signIn.CompleteAsync(Profile, null, false, default);

        Assert.NotNull(result.TwoFactorChallenge);
        Assert.Null(result.Reactivation);
        Assert.True(user.IsDeactivated);

        var second = new SignInTwoFactorHandler(sessions.Tickets, sessions.Accounts, new TwoFactorCodes(null!, _clock),
            sessions.Throttle, sessions.Flow, sessions.UnitOfWork, _clock);
        var outcome = await second.HandleAsync(new SignInTwoFactor(result.TwoFactorChallenge, null, recovery), default);

        Assert.Equal(SignInStepDto.AccountDeactivated, outcome.Step!.Code);
        Assert.True(user.IsDeactivated);
        Assert.Null(sessions.Cookies.RefreshToken);
    }

    private (GoogleAccountSignIn SignIn, SessionKit Sessions) CreateSignIn()
    {
        var sessions = new SessionKit(_users, _clock);
        var signIn = new GoogleAccountSignIn(new GoogleAccounts(_users), _users, new FakeRoleRepository(),
            new FakeGoogleLinkRepository(), new FakePasswordManager(), new FakeRequestLanguage(), Options.Create(new TermsConfiguration()),
            sessions.Flow, _clock);
        return (signIn, sessions);
    }

    private sealed class GoogleAccounts(FakeUserRepository users) : IGoogleAccountRepository
    {
        public Task<_Identity?> FindAsync(string subject, CancellationToken cancellationToken)
        {
            var user = users.Users.SingleOrDefault(user => !user.IsDeleted && user.GoogleSubject == subject);
            if (user is not null)
            {
                typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(user, new Role("User"));
            }

            return Task.FromResult(user);
        }

        public Task<bool> LinkAsync(Guid userId, string subject, string email, DateTime now, CancellationToken cancellationToken)
        {
            users.Users.Single(user => user.Id == userId).LinkGoogle(subject, email, now);
            return Task.FromResult(true);
        }
    }
}
