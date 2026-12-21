using Identity.Application.Account;
using Identity.Application.Messages;
using Identity.Application.Security;
using Identity.Application.Validators;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>"Potwierdź, że to Ty" (mockup group C): the proof, its ways, limits and the actions that need it.</summary>
public class ReauthTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly FakeSecretProtector _protector = new();
    private readonly FakeCooldowns _cooldowns = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;

    public ReauthTests()
    {
        _kit = new SessionKit(_users, _time);
        _user = _users.AddUser();
        _kit.Cookies.SignedInUserId = _user.Id;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private ReauthProofs Proofs => _kit.Proofs;

    private Task<ReauthResult> PasswordAsync(string password = "password") =>
        new ConfirmReauthPasswordHandler(_kit.Actions, Proofs).HandleAsync(new ConfirmReauthPassword(_user.Id, password), default);

    private Task<ReauthResult> AppCodeAsync(string? code, string? recovery = null) =>
        new ConfirmReauthTwoFactorHandler(_kit.Actions, new TwoFactorCodes(_protector, _time), Proofs)
            .HandleAsync(new ConfirmReauthTwoFactor(_user.Id, code, recovery), default);

    private Task RequireAsync() => Proofs.RequireAsync(_user, default);

    private (string Secret, string Recovery) EnableTwoFactor()
    {
        var secret = Totp.NewSecret();
        _user.StartTwoFactorSetup(_protector.Protect(secret), Now);
        _user.EnableTwoFactor(0, [RecoveryCodes.Hash("abcd-1234")], Now);
        return (secret, "abcd-1234");
    }

    // ---- the proof ----

    [Fact]
    public async Task Nothing_is_allowed_without_a_confirmation()
    {
        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
        Assert.False((await Proofs.StatusAsync(_user, default)).Confirmed);
    }

    [Fact]
    public async Task The_right_password_confirms_for_ten_minutes_and_then_it_expires()
    {
        var result = await PasswordAsync();

        Assert.Equal(new ReauthResult(true, false, Now.AddMinutes(10)), result);
        await RequireAsync();
        _time.Advance(TimeSpan.FromMinutes(9));
        await RequireAsync();

        _time.Advance(TimeSpan.FromMinutes(1));
        await Assert.ThrowsAsync<ReauthExpiredException>(RequireAsync);
        var status = await Proofs.StatusAsync(_user, default);
        Assert.Equal((false, true), (status.Confirmed, status.Expired));
    }

    [Fact]
    public async Task A_confirmation_of_another_account_or_an_older_state_of_the_account_does_not_count()
    {
        await PasswordAsync();
        var other = _users.AddUser("bob@example.com");
        await Assert.ThrowsAsync<ReauthRequiredException>(() => Proofs.RequireAsync(other, default));

        // A password change, a block, a role change… renew the stamp: the confirmation is gone with the old state.
        _user.RenewSessions(Now);
        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
    }

    [Fact]
    public async Task A_confirmation_made_in_another_sign_in_does_not_count()
    {
        await PasswordAsync();
        var proof = _kit.ReauthCookie.Proof!;
        _kit.ReauthCookie.Proof = proof with { SessionId = Guid.NewGuid() };

        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
    }

    // ---- the password ----

    [Fact]
    public async Task A_wrong_password_says_how_many_tries_are_left_and_then_locks()
    {
        for (var left = 4; left >= 1; left--)
        {
            var wrong = await Assert.ThrowsAsync<InvalidPasswordException>(() => PasswordAsync(FakePasswordManager.WrongPassword));
            Assert.Equal(left, wrong.Details!["attemptsLeft"]);
        }

        var locked = await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => PasswordAsync(FakePasswordManager.WrongPassword));
        Assert.True((int)locked.Details!["retryAfterSeconds"]! > 0);
        // Even the right one is refused while it is locked, and nothing was confirmed.
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => PasswordAsync());
        Assert.Null(_kit.ReauthCookie.Proof);
    }

    [Fact]
    public async Task An_account_without_a_password_cannot_use_it()
    {
        _user.MarkPasswordUnknown();

        await Assert.ThrowsAsync<ReauthMethodUnavailableException>(() => PasswordAsync());
    }

    // ---- the second step ----

    [Fact]
    public async Task With_two_step_the_first_way_is_only_half_and_the_app_code_completes_it()
    {
        var (secret, _) = EnableTwoFactor();

        Assert.Equal(new ReauthResult(false, true, null), await PasswordAsync());
        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
        Assert.True((await Proofs.StatusAsync(_user, default)).FirstStepDone);

        var result = await AppCodeAsync(Totp.CodeAt(secret, Now));

        Assert.Equal(new ReauthResult(true, false, Now.AddMinutes(10)), result);
        await RequireAsync();
    }

    [Fact]
    public async Task A_wrong_app_code_confirms_nothing_and_counts_on_the_limit()
    {
        EnableTwoFactor();
        await PasswordAsync();

        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() => AppCodeAsync("000000"));

        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
        Assert.Equal(Now.AddMinutes(10), _kit.ReauthCookie.Proof!.ExpiresAt);
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        var (_, recovery) = EnableTwoFactor();
        await PasswordAsync();

        await AppCodeAsync(null, recovery);
        await RequireAsync();

        // A new first step, then the same code again: it is used up.
        await PasswordAsync();
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() => AppCodeAsync(null, recovery));
    }

    [Fact]
    public async Task The_second_step_needs_the_first_one_and_spends_no_attempt_without_it()
    {
        var (secret, _) = EnableTwoFactor();

        await Assert.ThrowsAsync<ReauthFirstStepRequiredException>(() => AppCodeAsync(Totp.CodeAt(secret, Now)));
        Assert.Empty(_kit.Attempts.Rows);
    }

    [Fact]
    public async Task The_second_step_of_an_account_without_two_step_is_refused()
    {
        await PasswordAsync();

        await Assert.ThrowsAsync<TwoFactorNotEnabledException>(() => AppCodeAsync("123456"));
    }

    // ---- the e-mail code ----

    private RequestReauthEmailCodeHandler RequestHandler => new(_kit.Actions, _kit.Throttle, _kit.Publisher, _kit.UnitOfWork,
        _kit.SignInCodes, _cooldowns, Options.Create(_kit.CodeConfiguration));

    private async Task<string> CodeAsync()
    {
        await RequestHandler.HandleAsync(new RequestReauthEmailCode(_user.Id), default);
        var request = _kit.Publisher.Published.OfType<SendSignInCode>().Last();
        await _kit.CodeEmails.SendAsync(request, default);
        return (await _kit.Codes.IssueAsync(_user.Id, _user.AccessStamp, request.Id, default))!;
    }

    private Task<ReauthResult> UseCodeAsync(string code) =>
        new ConfirmReauthEmailCodeHandler(_kit.Actions, _kit.Throttle, _kit.Codes, Proofs)
            .HandleAsync(new ConfirmReauthEmailCode(_user.Id, code), default);

    [Fact]
    public async Task The_code_request_asks_for_the_reauth_mail_and_holds_a_second_one_back_for_a_minute()
    {
        var sent = await RequestHandler.HandleAsync(new RequestReauthEmailCode(_user.Id), default);
        Assert.Equal(60, sent.ResendInSeconds);
        var request = Assert.Single(_kit.Publisher.Published.OfType<SendSignInCode>());
        Assert.True(request.Reauth);

        await _kit.CodeEmails.SendAsync(request, default);
        var notice = Assert.Single(_kit.Publisher.Published.OfType<AccountNoticeEmail>());
        Assert.Equal((AccountNoticeKind.ReauthCode, _user.Email), (notice.Kind, notice.Email));

        // Within the cooldown nothing more is mailed, and the answer is the same.
        Assert.Equal(60, (await RequestHandler.HandleAsync(new RequestReauthEmailCode(_user.Id), default)).ResendInSeconds);
        Assert.Single(_kit.Publisher.Published.OfType<SendSignInCode>());
    }

    [Fact]
    public async Task The_right_e_mail_code_confirms_and_works_once()
    {
        var code = await CodeAsync();

        Assert.True((await UseCodeAsync(code)).Confirmed);
        await RequireAsync();
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => UseCodeAsync(code));
    }

    [Fact]
    public async Task A_wrong_e_mail_code_confirms_nothing()
    {
        await CodeAsync();

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => UseCodeAsync("000000"));
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => UseCodeAsync("nope"));
        Assert.Null(_kit.ReauthCookie.Proof);
    }

    [Fact]
    public async Task With_two_step_the_e_mail_code_is_also_only_the_first_way()
    {
        EnableTwoFactor();

        var result = await UseCodeAsync(await CodeAsync());

        Assert.Equal(new ReauthResult(false, true, null), result);
        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
    }

    // ---- Google (c10 / c11) ----

    [Fact]
    public async Task The_connected_google_account_confirms_and_another_one_does_not()
    {
        var handler = new ConfirmReauthGoogleHandler(_kit.Actions, Proofs);
        await Assert.ThrowsAsync<ReauthMethodUnavailableException>(() => handler.HandleAsync(new ConfirmReauthGoogle(_user.Id, "google-1"), default));
        _user.LinkGoogle("google-1", "anna@gmail.com");

        await Assert.ThrowsAsync<ReauthMethodUnavailableException>(() => handler.HandleAsync(new ConfirmReauthGoogle(_user.Id, "google-2"), default));
        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);

        Assert.Equal(new ReauthResult(true, false, Now.AddMinutes(10)), await handler.HandleAsync(new ConfirmReauthGoogle(_user.Id, "google-1"), default));
        await RequireAsync();
    }

    [Fact]
    public async Task With_two_step_google_is_only_the_first_way()
    {
        EnableTwoFactor();
        _user.LinkGoogle("google-1", "anna@gmail.com");

        var result = await new ConfirmReauthGoogleHandler(_kit.Actions, Proofs).HandleAsync(new ConfirmReauthGoogle(_user.Id, "google-1"), default);

        Assert.Equal(new ReauthResult(false, true, null), result);
        await Assert.ThrowsAsync<ReauthRequiredException>(RequireAsync);
    }

    // ---- the actions that need the proof ----

    [Fact]
    public async Task Sensitive_actions_are_refused_without_a_confirmation_and_nothing_changes()
    {
        _user.LinkGoogle("google-1", "anna@gmail.com");
        var proofs = _kit.Proofs;

        await Assert.ThrowsAsync<ReauthRequiredException>(() => new RequestEmailChangeHandler(_kit.Actions, _kit.Accounts, proofs)
            .HandleAsync(new RequestEmailChange(_user.Id, "new@example.com"), default));
        await Assert.ThrowsAsync<ReauthRequiredException>(() => new UnlinkGoogleHandler(_kit.Actions, proofs)
            .HandleAsync(new UnlinkGoogle(_user.Id), default));
        await Assert.ThrowsAsync<ReauthRequiredException>(() => new RemoveTrustedBrowserHandler(_kit.Browsers, _kit.Actions, proofs)
            .HandleAsync(new RemoveTrustedBrowser(_user.Id, "x"), default));
        await Assert.ThrowsAsync<ReauthRequiredException>(() => new RemoveAllTrustedBrowsersHandler(_kit.Browsers, _kit.Actions, proofs)
            .HandleAsync(new RemoveAllTrustedBrowsers(_user.Id), default));

        Assert.Null(_user.PendingEmail);
        Assert.NotNull(_user.GoogleSubject);
    }

    [Fact]
    public async Task A_confirmed_person_changes_the_address_within_ten_minutes_but_not_after()
    {
        await PasswordAsync();
        var handler = new RequestEmailChangeHandler(_kit.Actions, _kit.Accounts, Proofs);

        await handler.HandleAsync(new RequestEmailChange(_user.Id, "new@example.com"), default);
        Assert.Equal("new@example.com", _user.PendingEmail);

        _time.Advance(TimeSpan.FromMinutes(11));
        await Assert.ThrowsAsync<ReauthExpiredException>(() => handler.HandleAsync(new RequestEmailChange(_user.Id, "other@example.com"), default));
    }

    [Fact]
    public void The_requests_only_have_their_sizes_checked()
    {
        Assert.True(new ReauthPasswordRequestValidator().Validate(new ReauthPasswordRequest("x")).IsValid);
        Assert.False(new ReauthPasswordRequestValidator().Validate(new ReauthPasswordRequest(new string('x', 5000))).IsValid);
        Assert.False(new ReauthCodeRequestValidator().Validate(new ReauthCodeRequest(new string('1', 100))).IsValid);
        Assert.False(new ReauthTwoFactorRequestValidator().Validate(new ReauthTwoFactorRequest(null, new string('a', 100))).IsValid);
    }

    private sealed class FakeCooldowns : ISignUpCounterRepository
    {
        private readonly Dictionary<string, DateTime> _last = [];

        public Task<int> ReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken) => Task.FromResult(1);

        public Task<bool> TryReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> TryReserveCooldownAsync(string key, TimeSpan cooldown, DateTime now, CancellationToken cancellationToken)
        {
            if (_last.TryGetValue(key, out var at) && now - at < cooldown)
            {
                return Task.FromResult(false);
            }

            _last[key] = now;
            return Task.FromResult(true);
        }

        public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
