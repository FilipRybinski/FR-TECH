using ActionTokens.Contracts;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Security;
using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

public class AccountFlowsTests
{
    private readonly FakeUserRepository _users = new();
    private readonly FakeActionTokensClient _tokens = new();
    private readonly FakeMessagePublisher _publisher = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

    private AccountEmails AccountEmails => new(_users, _tokens, _publisher, Options.Create(new AccountLinksConfiguration
    {
        ResetPasswordUrl = "https://fr-tech.pl/reset-password",
    }));

    private SessionKit? _kit;
    private SessionKit Kit => _kit ??= new SessionKit(_users, _time) { Publisher = _publisher, UnitOfWork = _unitOfWork };
    private FakeRefreshTokenRepository _refreshTokens => Kit.RefreshTokens;

    private ResetPasswordHandler ResetHandler =>
        new(_tokens, Kit.Accounts, Kit.Actions, new FakePasswordManager(), _unitOfWork, Kit.BrowserScope,
            new TwoFactorCodes(new FakeSecretProtector(), _time), Kit.Throttle);

    // --- background sending (SendAccountEmail consumer) ---

    [Fact]
    public async Task Reset_email_uses_a_reset_token_and_link()
    {
        var user = _users.AddUser();

        await AccountEmails.SendAsync(new SendAccountEmail(Guid.NewGuid(), user.Id, AccountEmailKind.PasswordReset), default);

        var email = Assert.IsType<ResetPasswordEmail>(Assert.Single(_publisher.Published));
        Assert.StartsWith("https://fr-tech.pl/reset-password#token=", email.ResetUrl);
        Assert.Equal(ActionTokenPurpose.PasswordReset, Assert.Single(_tokens.Issued).Purpose);
    }

    [Fact]
    public async Task Throttled_token_publishes_nothing()
    {
        _tokens.Throttle = true;

        var outcome = await AccountEmails.SendAsync(
            new SendAccountEmail(Guid.NewGuid(), _users.AddUser().Id, AccountEmailKind.PasswordReset), default);

        Assert.Equal(AccountEmailOutcome.Throttled, outcome);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Legacy_confirmation_is_always_discarded_without_a_token()
    {
        var confirmed = _users.AddUser(confirmed: true);

        Assert.Equal(AccountEmailOutcome.NotNeeded,
            await AccountEmails.SendAsync(new SendAccountEmail(Guid.NewGuid(), confirmed.Id, AccountEmailKind.Confirmation), default));
        Assert.Equal(AccountEmailOutcome.NotNeeded,
            await AccountEmails.SendAsync(new SendAccountEmail(Guid.NewGuid(), Guid.NewGuid(), AccountEmailKind.Confirmation), default));
        Assert.Empty(_tokens.Issued);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public void Link_builder_appends_to_an_existing_query() =>
        Assert.Equal("https://x/p?lang=pl&token=a", AccountEmails.BuildLink("https://x/p?lang=pl", "a"));

    [Fact]
    public void Link_builder_can_put_the_token_in_the_fragment() =>
        Assert.Equal("https://x/reset-password#token=a%2Bb", AccountEmails.BuildLink("https://x/reset-password", "a+b", inFragment: true));

    // --- requests that queue an e-mail ---

    [Fact]
    public async Task Forgot_password_queues_the_same_request_for_an_unknown_and_a_known_address()
    {
        _users.AddUser();
        var handler = new ForgotPasswordHandler(_publisher, _unitOfWork);

        await handler.HandleAsync(new ForgotPassword("ghost@example.com"), default);
        await handler.HandleAsync(new ForgotPassword("  Anna@Example.com "), default);

        var messages = _publisher.Published.Cast<SendAccountEmail>().ToList();
        Assert.Equal(2, messages.Count);
        // Nothing is looked up on the request path, so the two requests do the same work and take the same time.
        Assert.All(messages, m => Assert.Equal((Guid.Empty, AccountEmailKind.PasswordReset), (m.UserId, m.Kind)));
        Assert.Equal(["ghost@example.com", "anna@example.com"], messages.Select(m => m.Email));
        Assert.Equal(2, _unitOfWork.Saves);
        Assert.Empty(_tokens.Issued);
    }

    [Fact]
    public async Task The_background_step_sends_a_reset_only_to_an_address_that_has_an_account()
    {
        var user = _users.AddUser();

        var known = await AccountEmails.SendAsync(
            new SendAccountEmail(Guid.NewGuid(), Guid.Empty, AccountEmailKind.PasswordReset, "anna@example.com"), default);
        var unknown = await AccountEmails.SendAsync(
            new SendAccountEmail(Guid.NewGuid(), Guid.Empty, AccountEmailKind.PasswordReset, "ghost@example.com"), default);

        Assert.Equal((AccountEmailOutcome.Sent, AccountEmailOutcome.UserGone), (known, unknown));
        Assert.Single(_tokens.Issued);
        Assert.Equal(user.Email, Assert.IsType<ResetPasswordEmail>(Assert.Single(_publisher.Published)).Email);
    }

    // --- links: change and consume in one transaction ---

    [Fact]
    public async Task Reset_token_for_email_confirmation_is_not_accepted()
    {
        var user = _users.AddUser();
        _tokens.Valid[(ActionTokenPurpose.EmailConfirmation, "t")] = user.Id;

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));
        Assert.Equal("hash", Assert.Single(_users.Users).Password);
    }

    private void ResetToken(_Identity user, string token = "t", bool withStamp = true)
    {
        _tokens.Valid[(ActionTokenPurpose.PasswordReset, token)] = user.Id;
        if (withStamp) _tokens.Stamps[(ActionTokenPurpose.PasswordReset, token)] = user.AccessStamp;
    }

    private ValidateResetPasswordHandler CheckHandler => new(_tokens, Kit.Accounts);

    [Fact]
    public async Task Reset_check_accepts_a_working_link_and_changes_nothing()
    {
        var user = _users.AddUser();
        var stamp = user.AccessStamp;
        ResetToken(user);

        Assert.False((await CheckHandler.HandleAsync(new ValidateResetPassword("t"), default)).TwoFactorRequired);
        Assert.False((await CheckHandler.HandleAsync(new ValidateResetPassword("t"), default)).TwoFactorRequired);

        Assert.Equal("hash", user.Password);
        Assert.Equal(stamp, user.AccessStamp);
        Assert.True(_tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "t")));
        Assert.Equal(0, _unitOfWork.Commits);
        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task Reset_check_gives_the_same_refusal_for_unknown_used_stale_unconfirmed_and_other_purpose_links()
    {
        var used = _users.AddUser("used@example.com");
        ResetToken(used, "used");
        await ResetHandler.HandleAsync(new ResetPassword("used", "newpassword1"), default);
        var stale = _users.AddUser("stale@example.com");
        ResetToken(stale, "stale");
        stale.SetPassword("hashed:changed-meanwhile", _time.GetUtcNow().UtcDateTime);
        var unconfirmed = _users.AddUser("new@example.com", confirmed: false);
        ResetToken(unconfirmed, "unconfirmed");
        var unstamped = _users.AddUser("old@example.com");
        ResetToken(unstamped, "unstamped", withStamp: false);
        var other = _users.AddUser("other@example.com");
        _tokens.Valid[(ActionTokenPurpose.EmailConfirmation, "other")] = other.Id;
        _tokens.Valid[(ActionTokenPurpose.PasswordReset, "ghost")] = Guid.NewGuid();
        _tokens.Stamps[(ActionTokenPurpose.PasswordReset, "ghost")] = Guid.NewGuid();

        foreach (var token in new[] { "unknown", "used", "stale", "unconfirmed", "unstamped", "other", "ghost" })
        {
            var failure = await Assert.ThrowsAsync<InvalidAccountLinkException>(
                () => CheckHandler.HandleAsync(new ValidateResetPassword(token), default));
            Assert.Equal(new InvalidAccountLinkException().Message, failure.Message);
        }
    }

    [Fact]
    public async Task Reset_password_sets_the_new_hash_and_renews_the_stamp()
    {
        var user = _users.AddUser();
        var stamp = user.AccessStamp;
        ResetToken(user);

        await ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default);

        Assert.Equal("hashed:newpassword1", user.Password);
        Assert.NotEqual(stamp, user.AccessStamp);
        Assert.Equal(1, _unitOfWork.Commits);
    }

    /// <summary>A token issued before the stamp existed must not work: the stamp is what ties a link to the account's state.</summary>
    [Fact]
    public async Task Reset_password_refuses_a_token_without_a_stamp()
    {
        var user = _users.AddUser();
        ResetToken(user, withStamp: false);

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));

        Assert.Equal("hash", user.Password);
        Assert.True(_tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "t")));
        Assert.Equal(0, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Reset_password_refuses_a_link_issued_for_an_earlier_state_of_the_account()
    {
        var user = _users.AddUser();
        ResetToken(user);
        user.SetPassword("hashed:changed-meanwhile", _time.GetUtcNow().UtcDateTime);

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));

        Assert.Equal("hashed:changed-meanwhile", user.Password);
        Assert.True(_tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "t")));
    }

    /// <summary>An unconfirmed account is claimed through the mailbox sign-up; a reset link never confirms it.</summary>
    [Fact]
    public async Task Reset_password_refuses_an_unconfirmed_account_and_does_not_confirm_it()
    {
        var user = _users.AddUser(confirmed: false);
        ResetToken(user);

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));

        Assert.Equal("hash", user.Password);
        Assert.False(user.IsEmailConfirmed);
        Assert.True(_tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "t")));
    }

    [Fact]
    public async Task Reset_email_is_bound_to_the_account_stamp_and_not_sent_to_an_unconfirmed_account()
    {
        var confirmed = _users.AddUser();
        var unconfirmed = _users.AddUser("new@example.com", confirmed: false);

        Assert.Equal(AccountEmailOutcome.Sent,
            await AccountEmails.SendAsync(new SendAccountEmail(Guid.NewGuid(), confirmed.Id, AccountEmailKind.PasswordReset), default));
        Assert.Equal(AccountEmailOutcome.NotNeeded,
            await AccountEmails.SendAsync(new SendAccountEmail(Guid.NewGuid(), unconfirmed.Id, AccountEmailKind.PasswordReset), default));
        Assert.Equal(AccountEmailOutcome.NotNeeded,
            await AccountEmails.SendAsync(new SendAccountEmail(Guid.NewGuid(), unconfirmed.Id, AccountEmailKind.SetPassword), default));

        Assert.Equal(confirmed.AccessStamp, Assert.Single(_tokens.IssuedStamps));
        Assert.Single(_publisher.Published);
    }

    [Fact]
    public async Task Reset_password_signs_the_user_out_everywhere()
    {
        var user = _users.AddUser();
        var other = _users.AddUser("other@example.com");
        var now = _time.GetUtcNow().UtcDateTime;
        await _refreshTokens.AddAsync(new RefreshToken(user.Id, Guid.NewGuid(), new string('a', 64), true, now, now.AddDays(1), now.AddDays(90)), default);
        await _refreshTokens.AddAsync(new RefreshToken(other.Id, Guid.NewGuid(), new string('b', 64), true, now, now.AddDays(1), now.AddDays(90)), default);
        ResetToken(user);

        await ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default);

        Assert.True(_refreshTokens.Tokens[0].IsRevoked);
        Assert.False(_refreshTokens.Tokens[1].IsRevoked);
    }

    [Fact]
    public async Task Reset_password_forgets_the_old_browsers_and_remembers_the_reset_browser()
    {
        var user = _users.AddUser();
        var other = _users.AddUser("other@example.com");
        var now = _time.GetUtcNow().UtcDateTime;
        var oldBrowser = BrowserId.Create();
        Kit.Cookies.BrowserId = oldBrowser;
        Kit.Browsers.Upsert(user.Id, BrowserId.Hash(oldBrowser), now);
        Kit.Browsers.Upsert(user.Id, "browser-2", now);
        Kit.Browsers.Upsert(other.Id, "browser-3", now);
        ResetToken(user);

        await ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default);

        var browser = Assert.IsType<string>(Kit.Cookies.BrowserId);
        Assert.NotEqual(oldBrowser, browser);
        Assert.Equal(now + KnownBrowser.Lifetime, Kit.Cookies.BrowserIdExpiresAt);
        Assert.Equal((user.Id, BrowserId.Hash(browser)), Assert.Single(Kit.Browsers.Rows.Keys, key => key.UserId == user.Id));
        Assert.Contains((other.Id, "browser-3"), Kit.Browsers.Rows.Keys);
        Assert.Null(Kit.Cookies.Cookie);
        Assert.Null(Kit.Cookies.RefreshToken);
    }

    private (_Identity User, string Recovery) TwoFactorUser()
    {
        var user = _users.AddUser();
        var now = _time.GetUtcNow().UtcDateTime;
        var recovery = RecoveryCodes.Generate().First();
        user.StartTwoFactorSetup("fixture", now);
        user.EnableTwoFactor(0, [RecoveryCodes.Hash(recovery)], now);
        ResetToken(user);
        return (user, recovery);
    }

    private string CounterKey(_Identity user) => SignInThrottle.KeyFor(SignInCounter.TwoFactor, user.Email);

    [Fact]
    public async Task Reset_check_tells_upfront_that_a_two_factor_account_needs_a_code_without_counting_anything()
    {
        var (user, _) = TwoFactorUser();

        Assert.True((await CheckHandler.HandleAsync(new ValidateResetPassword("t"), default)).TwoFactorRequired);

        Assert.Equal(0, _unitOfWork.Commits);
        Assert.True(_tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "t")));
        Assert.NotNull(user.TwoFactorSecret);
    }

    [Fact]
    public async Task A_good_link_without_a_code_changes_nothing_on_a_two_factor_account()
    {
        var (user, _) = TwoFactorUser();
        var stamp = user.AccessStamp;
        var password = user.Password;

        await Assert.ThrowsAsync<TwoFactorStepRequiredException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));
        await Assert.ThrowsAsync<TwoFactorStepRequiredException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1", " "), default));

        Assert.Equal(password, user.Password);
        Assert.Equal(stamp, user.AccessStamp);
        Assert.Equal(0, _unitOfWork.Commits);
        Assert.DoesNotContain(CounterKey(user), Kit.Attempts.Rows.Keys);
        Assert.Empty(_publisher.Published);
        Assert.Equal(0, Kit.Cookies.BrowserIdSets);
    }

    [Fact]
    public async Task A_bad_link_does_not_say_that_the_account_has_two_steps()
    {
        var (user, _) = TwoFactorUser();
        _tokens.Stamps[(ActionTokenPurpose.PasswordReset, "t")] = Guid.NewGuid();

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("nope", "newpassword1"), default));
        Assert.DoesNotContain(CounterKey(user), Kit.Attempts.Rows.Keys);
    }

    [Fact]
    public async Task A_wrong_code_changes_nothing_and_counts_as_an_attempt()
    {
        var (user, _) = TwoFactorUser();
        var stamp = user.AccessStamp;
        var password = user.Password;

        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1", "ABCD-EFGH"), default));

        Assert.Equal(password, user.Password);
        Assert.Equal(stamp, user.AccessStamp);
        Assert.Equal(1, Kit.Attempts.Rows[CounterKey(user)].Count);
    }

    [Fact]
    public async Task A_locked_counter_answers_429_even_with_the_right_code()
    {
        var (user, recovery) = TwoFactorUser();
        var now = _time.GetUtcNow().UtcDateTime;
        Kit.Attempts.Rows[CounterKey(user)] = (0, now, now.AddMinutes(5));

        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1", recovery), default));

        Assert.NotEqual("hashed:newpassword1", user.Password);
        Assert.All(user.RecoveryCodes, c => Assert.Null(c.UsedAt));
    }

    [Fact]
    public async Task A_recovery_code_resets_once_and_does_not_remember_the_browser()
    {
        var (user, recovery) = TwoFactorUser();

        await ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1", recovery), default);

        Assert.Equal("hashed:newpassword1", user.Password);
        Assert.All(user.RecoveryCodes, c => Assert.NotNull(c.UsedAt));
        Assert.Equal(0, Kit.Cookies.BrowserIdSets);
        Assert.Empty(Kit.Browsers.Rows);

        // The same code on a second reset (a new link) is spent.
        ResetToken(user, "t2");
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            ResetHandler.HandleAsync(new ResetPassword("t2", "another-password1", recovery), default));
    }

    [Fact]
    public async Task A_code_is_not_asked_on_an_account_without_two_steps()
    {
        var user = _users.AddUser();
        ResetToken(user);

        await ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default);

        Assert.DoesNotContain(CounterKey(user), Kit.Attempts.Rows.Keys);
    }

    [Fact]
    public async Task Reset_password_is_rolled_back_when_the_token_was_used_in_the_meantime()
    {
        var user = _users.AddUser();
        ResetToken(user);
        _tokens.UsedConcurrently = true;

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => ResetHandler.HandleAsync(new ResetPassword("t", "newpassword1"), default));

        Assert.Equal((0, 1), (_unitOfWork.Commits, _unitOfWork.Rollbacks));
        Assert.Equal(0, Kit.Cookies.BrowserIdSets);
    }

    [Fact]
    public async Task Sign_in_with_an_unconfirmed_email_is_refused_without_a_session()
    {
        _users.AddUser(confirmed: false);
        var kit = new SessionKit(_users, _time);

        await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
            kit.SignIn.HandleAsync(new SignIn("anna@example.com", "password"), default));
        Assert.Null(kit.Cookies.Cookie);
        Assert.Null(kit.Cookies.RefreshToken);
    }
}
