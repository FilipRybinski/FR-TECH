using ActionTokens.Contracts;
using Identity.Application.Account;
using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Validators;
using Identity.Contracts;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Identity.Core.Configuration;
using Identity.Core.Dictionary;
using Shared.Core.Access;
using Shared.Core.Exceptions;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Account settings, docs/ARCHITECTURE.md § 3.2: password, e-mail, 2FA, sessions, deactivation, deletion.</summary>
public class AccountSettingsTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly FakeActionTokensClient _tokens = new();
    private readonly FakeAdminUserRepository _admins = new();
    private readonly FakeSecretProtector _protector = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;

    public AccountSettingsTests()
    {
        _kit = new SessionKit(_users, _time);
        _user = _users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_user, new Role("User"));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private AccountActions Actions => _kit.Actions;
    private static ReauthProofs Confirmed => new AlwaysConfirmedProofs();
    private TwoFactorCodes Codes => new(_protector, _time);

    private AccountLifecycle Lifecycle => new(Actions, _admins, _kit.Sessions, _kit.DisableRequests,
        Options.Create(new AdministrationConfiguration()));

    private async Task<SignInOutcome> SignInAsync(string password = "password") =>
        await _kit.SignIn.HandleAsync(new SignIn(_user.Email, password), default);

    private IEnumerable<T> Published<T>() => _kit.Publisher.Published.OfType<T>();

    /// <summary>Two devices: this browser (holding the refresh cookie of the second sign-in) and another one.</summary>
    private async Task<(Guid Other, Guid Current)> TwoSessionsAsync()
    {
        await SignInAsync();
        var other = _kit.SessionsRepository.Sessions[^1].Id;
        await SignInAsync();
        return (other, _kit.SessionsRepository.Sessions[^1].Id);
    }

    // ---- TOTP and recovery codes ----

    [Fact]
    public void Totp_matches_the_RFC_6238_vector_and_refuses_a_used_step()
    {
        // RFC 6238 appendix B, SHA-1, T = 59 s: 94287082 (8 digits) → the last 6.
        const string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var moment = DateTime.UnixEpoch.AddSeconds(59);

        Assert.Equal("287082", Totp.CodeAt(secret, moment));
        Assert.Equal(1, Totp.Verify(secret, "287 082", moment, null));
        Assert.Null(Totp.Verify(secret, "287082", moment, lastAcceptedStep: 1));
        Assert.Null(Totp.Verify(secret, "28708", moment, null));
    }

    [Fact]
    public void Totp_accepts_one_step_of_clock_drift_but_not_two()
    {
        var secret = Totp.NewSecret();
        Assert.NotNull(Totp.Verify(secret, Totp.CodeAt(secret, Now.AddSeconds(-30)), Now, null));
        Assert.Null(Totp.Verify(secret, Totp.CodeAt(secret, Now.AddSeconds(-90)), Now, null));
    }

    [Fact]
    public void Recovery_codes_are_ten_distinct_and_hashing_ignores_case_dash_and_spaces()
    {
        var codes = RecoveryCodes.Generate();

        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, code => Assert.True(RecoveryCodes.IsWellFormed(code)));
        Assert.Equal(RecoveryCodes.Hash("abcd-1234"), RecoveryCodes.Hash(" ABCD1234 "));
        Assert.False(RecoveryCodes.IsWellFormed("abcd-123"));
    }

    // ---- password (package 3) ----

    [Fact]
    public async Task Change_password_keeps_this_device_signs_out_the_others_and_e_mails_a_notice()
    {
        var (other, current) = await TwoSessionsAsync();

        await new ChangePasswordHandler(Actions).HandleAsync(new ChangePassword(_user.Id, "password", "newpassword1"), default);

        Assert.Equal("hashed:newpassword1", _user.Password);
        Assert.NotNull(_kit.SessionsRepository.Sessions.Single(s => s.Id == other).RevokedAt);
        Assert.Null(_kit.SessionsRepository.Sessions.Single(s => s.Id == current).RevokedAt);
        Assert.Single(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.PasswordChanged);
        Assert.Equal(_user.AccessStamp, Assert.Single(Published<UserAccessChanged>()).AccessStamp);
        Assert.Equal(1, _kit.UnitOfWork.Saves);
    }

    [Fact]
    public async Task A_wrong_current_password_is_refused_and_counts_toward_the_sign_in_limit()
    {
        await Assert.ThrowsAsync<InvalidPasswordException>(() =>
            new ChangePasswordHandler(Actions).HandleAsync(new ChangePassword(_user.Id, FakePasswordManager.WrongPassword, "newpassword1"), default));

        Assert.Equal(1, _kit.Attempts.Rows[SignInThrottle.KeyFor(SignInCounter.Settings, _user.Email)].Count);
        Assert.Equal("hash", _user.Password);
    }

    [Fact]
    public async Task An_account_without_a_password_gets_a_set_password_link_instead_of_a_change()
    {
        _user.MarkPasswordUnknown();

        await Assert.ThrowsAsync<PasswordRequiredException>(() =>
            new ChangePasswordHandler(Actions).HandleAsync(new ChangePassword(_user.Id, "x", "newpassword1"), default));
        await new SendSetPasswordLinkHandler(Actions).HandleAsync(new SendSetPasswordLink(_user.Id), default);

        Assert.Equal(AccountEmailKind.SetPassword, Assert.Single(Published<SendAccountEmail>()).Kind);
    }

    [Fact]
    public async Task Set_password_link_is_refused_when_the_account_has_a_password()
    {
        await Assert.ThrowsAsync<PasswordAlreadySetException>(() =>
            new SendSetPasswordLinkHandler(Actions).HandleAsync(new SendSetPasswordLink(_user.Id), default));
    }

    [Theory]
    [InlineData("password1", "password1", "PASSWORD_UNCHANGED")]
    [InlineData("password1", "short1", "MinimumLengthValidator")]
    [InlineData("password1", "nodigitshere", "PASSWORD_NEEDS_DIGIT")]
    [InlineData("", "newpassword1", "NotEmptyValidator")]
    public void Change_password_validation(string current, string next, string code)
    {
        var result = new ChangePasswordRequestValidator().Validate(new ChangePasswordRequest(current, next));
        Assert.Contains(result.Errors, e => e.ErrorCode == code);
    }

    // ---- e-mail change (package 4) ----

    [Fact]
    public async Task Requesting_an_e_mail_change_keeps_the_old_address_until_the_link_is_opened()
    {
        await new RequestEmailChangeHandler(Actions, _kit.Accounts, Confirmed)
            .HandleAsync(new RequestEmailChange(_user.Id, " New@Example.com "), default);

        Assert.Equal("anna@example.com", _user.Email);
        Assert.Equal("new@example.com", _user.PendingEmail);
        Assert.Equal(AccountEmailKind.EmailChange, Assert.Single(Published<SendAccountEmail>()).Kind);
        var notice = Assert.Single(Published<AccountNoticeEmail>());
        Assert.Equal((AccountNoticeKind.EmailChangeRequested, "anna@example.com", "new@example.com"), (notice.Kind, notice.Email, notice.Detail));
    }

    [Fact]
    public async Task E_mail_change_to_the_same_or_a_taken_address_is_refused()
    {
        _users.AddUser("taken@example.com");
        var handler = new RequestEmailChangeHandler(Actions, _kit.Accounts, Confirmed);

        await Assert.ThrowsAsync<EmailUnchangedException>(() =>
            handler.HandleAsync(new RequestEmailChange(_user.Id, "ANNA@example.com"), default));
        await Assert.ThrowsAsync<EmailTakenByAnotherException>(() =>
            handler.HandleAsync(new RequestEmailChange(_user.Id, "taken@example.com"), default));
        Assert.Null(_user.PendingEmail);
    }

    [Fact]
    public async Task Confirming_the_change_switches_the_address_signs_out_everywhere_and_tells_the_old_mailbox()
    {
        await SignInAsync();
        _user.RequestEmailChange("new@example.com", Now);
        _tokens.Valid[(ActionTokenPurpose.EmailChange, "t")] = _user.Id;

        var result = await new ConfirmEmailChangeHandler(_tokens, _kit.Accounts, Actions, _kit.SignInCodes, _kit.UnitOfWork)
            .HandleAsync(new ConfirmEmailChange("t"), default);

        Assert.Equal("new@example.com", result.Email);
        Assert.Equal("new@example.com", _user.Email);
        Assert.Null(_user.PendingEmail);
        Assert.All(_kit.SessionsRepository.Sessions, s => Assert.NotNull(s.RevokedAt));
        var notice = Assert.Single(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.EmailChanged);
        Assert.Equal((AccountNoticeKind.EmailChanged, "anna@example.com"), (notice.Kind, notice.Email));
        Assert.Equal(1, _kit.UnitOfWork.Commits);
    }

    [Fact]
    public async Task A_change_link_without_a_pending_address_is_invalid()
    {
        _tokens.Valid[(ActionTokenPurpose.EmailChange, "t")] = _user.Id;

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
            new ConfirmEmailChangeHandler(_tokens, _kit.Accounts, Actions, _kit.SignInCodes, _kit.UnitOfWork).HandleAsync(new ConfirmEmailChange("t"), default));
    }

    [Fact]
    public async Task Cancelling_a_change_forgets_the_address_and_revokes_the_link()
    {
        _user.RequestEmailChange("new@example.com", Now);

        await new CancelEmailChangeHandler(Actions, _tokens).HandleAsync(new CancelEmailChange(_user.Id), default);

        Assert.Null(_user.PendingEmail);
        Assert.Contains((ActionTokenPurpose.EmailChange, _user.Id), _tokens.Revoked);
        await Assert.ThrowsAsync<NoPendingEmailChangeException>(() =>
            new ResendEmailChangeHandler(Actions).HandleAsync(new ResendEmailChange(_user.Id), default));
    }

    // ---- two-step verification (package 5) ----

    private async Task<(string Secret, IReadOnlyList<string> RecoveryCodes)> EnableTwoFactorAsync()
    {
        var options = Options.Create(_kit.TwoFactorConfiguration);
        var setup = await new SetupTwoFactorHandler(Actions, _protector, options).HandleAsync(new SetupTwoFactor(_user.Id, "password"), default);
        var codes = await new EnableTwoFactorHandler(Actions, _protector, options)
            .HandleAsync(new EnableTwoFactor(_user.Id, Totp.CodeAt(setup.Secret, Now)), default);
        _kit.Publisher.Published.Clear();
        // The enabling code used up this 30-second step: the next code comes from the next one.
        _time.Advance(TimeSpan.FromSeconds(30));
        return (setup.Secret, codes.RecoveryCodes);
    }

    [Fact]
    public async Task Enabling_2FA_stores_the_secret_protected_and_returns_ten_recovery_codes()
    {
        var (secret, codes) = await EnableTwoFactorAsync();

        Assert.True(_user.IsTwoFactorEnabled);
        Assert.Equal("protected:" + secret, _user.TwoFactorSecret);
        Assert.Equal(10, codes.Count);
        Assert.All(_user.RecoveryCodes, c => Assert.DoesNotContain(c.CodeHash, codes));
    }

    [Fact]
    public async Task Setup_starts_with_an_otpauth_link_for_the_QR_code()
    {
        var setup = await new SetupTwoFactorHandler(Actions, _protector, Options.Create(_kit.TwoFactorConfiguration))
            .HandleAsync(new SetupTwoFactor(_user.Id, "password"), default);

        Assert.StartsWith("otpauth://totp/FR-TECH%3Aanna%40example.com?secret=" + setup.Secret, setup.OtpauthUri);
        Assert.False(_user.IsTwoFactorEnabled);
    }

    [Fact]
    public async Task Enabling_with_a_wrong_code_or_after_the_setup_expired_fails()
    {
        var options = Options.Create(_kit.TwoFactorConfiguration);
        await new SetupTwoFactorHandler(Actions, _protector, options).HandleAsync(new SetupTwoFactor(_user.Id, "password"), default);
        var enable = new EnableTwoFactorHandler(Actions, _protector, options);

        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() => enable.HandleAsync(new EnableTwoFactor(_user.Id, "000000"), default));
        _time.Advance(TimeSpan.FromMinutes(11));
        await Assert.ThrowsAsync<TwoFactorSetupExpiredException>(() => enable.HandleAsync(new EnableTwoFactor(_user.Id, "000000"), default));
        Assert.False(_user.IsTwoFactorEnabled);
    }

    [Fact]
    public async Task Sign_in_with_2FA_asks_for_a_code_first_and_sets_no_cookie()
    {
        await EnableTwoFactorAsync();

        var outcome = await SignInAsync();

        Assert.Null(outcome.User);
        Assert.Equal(SignInStepDto.TwoFactorRequired, outcome.Step!.Code);
        Assert.NotNull(outcome.Step.Challenge);
        Assert.Null(_kit.Cookies.Cookie);
    }

    private SignInTwoFactorHandler SecondStep =>
        new(_kit.Tickets, _kit.Accounts, Codes, _kit.Throttle, _kit.Flow, _kit.UnitOfWork, _time);

    [Fact]
    public async Task The_second_step_signs_in_with_a_code_once()
    {
        var (secret, _) = await EnableTwoFactorAsync();
        var challenge = (await SignInAsync()).Step!.Challenge!;
        var code = Totp.CodeAt(secret, Now);
        Assert.DoesNotContain(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.NewSignIn);
        Assert.Null(_kit.Cookies.BrowserId);

        var outcome = await SecondStep.HandleAsync(new SignInTwoFactor(challenge, code, null), default);

        Assert.Equal(_user.Id, outcome.User!.Id);
        Assert.NotNull(_kit.Cookies.Cookie);
        var alert = Assert.Single(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.NewSignIn);
        Assert.Equal(_user.Email, alert.Email);
        Assert.NotNull(_kit.Cookies.BrowserId);
        // The same code cannot be replayed within its 30 seconds.
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            SecondStep.HandleAsync(new SignInTwoFactor(challenge, code, null), default));
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        var (_, codes) = await EnableTwoFactorAsync();
        var challenge = (await SignInAsync()).Step!.Challenge!;

        await SecondStep.HandleAsync(new SignInTwoFactor(challenge, null, codes[0].ToUpperInvariant()), default);

        Assert.Equal(9, _user.RecoveryCodes.Count(c => c.UsedAt is null));
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            SecondStep.HandleAsync(new SignInTwoFactor(challenge, null, codes[0]), default));
    }

    [Fact]
    public async Task An_expired_challenge_is_refused()
    {
        var (secret, _) = await EnableTwoFactorAsync();
        var challenge = (await SignInAsync()).Step!.Challenge!;
        _time.Advance(TimeSpan.FromMinutes(6));

        await Assert.ThrowsAsync<TwoFactorChallengeExpiredException>(() =>
            SecondStep.HandleAsync(new SignInTwoFactor(challenge, Totp.CodeAt(secret, Now), null), default));
    }

    [Fact]
    public async Task Wrong_codes_count_toward_the_limit_and_lock_the_address()
    {
        await EnableTwoFactorAsync();
        var challenge = (await SignInAsync()).Step!.Challenge!;

        for (var i = 0; i < _kit.ThrottlingConfiguration.MaxFailedAttempts - 1; i++)
        {
            await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
                SecondStep.HandleAsync(new SignInTwoFactor(challenge, "000000", null), default));
        }

        await Assert.ThrowsAnyAsync<CustomException>(() => SecondStep.HandleAsync(new SignInTwoFactor(challenge, "000000", null), default));
        var locked = await Assert.ThrowsAnyAsync<CustomException>(() =>
            SecondStep.HandleAsync(new SignInTwoFactor(challenge, "000000", null), default));
        Assert.Equal("TOO_MANY_ATTEMPTS", locked.Code);
    }

    [Fact]
    public async Task Disabling_2FA_needs_the_password_and_a_code()
    {
        var (secret, _) = await EnableTwoFactorAsync();
        var handler = new DisableTwoFactorHandler(Actions, Codes);

        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            handler.HandleAsync(new DisableTwoFactor(_user.Id, "password", "000000"), default));
        Assert.True(_user.IsTwoFactorEnabled);

        await handler.HandleAsync(new DisableTwoFactor(_user.Id, "password", Totp.CodeAt(secret, Now)), default);

        Assert.False(_user.IsTwoFactorEnabled);
        Assert.Empty(_user.RecoveryCodes);
        Assert.Equal(AccountNoticeKind.TwoFactorDisabled, Assert.Single(Published<AccountNoticeEmail>()).Kind);
    }

    private RegenerateRecoveryCodesHandler Regenerate => new(Actions, Codes);

    [Fact]
    public async Task New_recovery_codes_need_a_code_from_the_app_and_replace_the_old_ones()
    {
        var (secret, old) = await EnableTwoFactorAsync();

        var fresh = await Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, "password", Totp.CodeAt(secret, Now)), default);

        var hashes = _user.RecoveryCodes.Select(c => c.CodeHash).ToHashSet();
        Assert.All(fresh.RecoveryCodes, code => Assert.Contains(RecoveryCodes.Hash(code), hashes));
        Assert.DoesNotContain(RecoveryCodes.Hash(old[0]), hashes);
        Assert.Equal(fresh.RecoveryCodes.Count, _user.RecoveryCodes.Count);
    }

    [Fact]
    public async Task New_recovery_codes_can_be_asked_for_with_an_old_recovery_code()
    {
        var (_, old) = await EnableTwoFactorAsync();

        var fresh = await Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, "password", old[0]), default);

        Assert.DoesNotContain(RecoveryCodes.Hash(old[0]), _user.RecoveryCodes.Select(c => c.CodeHash));
        Assert.All(fresh.RecoveryCodes, code => Assert.Contains(RecoveryCodes.Hash(code), _user.RecoveryCodes.Select(c => c.CodeHash)));
    }

    [Fact]
    public async Task A_wrong_code_leaves_the_old_recovery_codes_working_and_counts_an_attempt()
    {
        var (_, old) = await EnableTwoFactorAsync();
        var before = _user.RecoveryCodes.Select(c => (c.CodeHash, c.UsedAt)).ToList();

        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
            Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, "password", "000000"), default));

        Assert.Equal(before, _user.RecoveryCodes.Select(c => (c.CodeHash, c.UsedAt)).ToList());
        Assert.Contains(RecoveryCodes.Hash(old[0]), _user.RecoveryCodes.Where(c => c.UsedAt is null).Select(c => c.CodeHash));
        Assert.DoesNotContain(Published<AccountNoticeEmail>(), n => n.Kind == AccountNoticeKind.RecoveryCodesRenewed);
        Assert.Contains(_kit.Attempts.Rows, row => row.Key == SignInThrottle.KeyFor(SignInCounter.Settings, _user.Email) && row.Value.Count == 1);
    }

    [Fact]
    public async Task A_wrong_password_refuses_even_with_a_good_code()
    {
        var (secret, _) = await EnableTwoFactorAsync();

        await Assert.ThrowsAnyAsync<CustomException>(() =>
            Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, FakePasswordManager.WrongPassword, Totp.CodeAt(secret, Now)), default));

        Assert.DoesNotContain(Published<AccountNoticeEmail>(), n => n.Kind == AccountNoticeKind.RecoveryCodesRenewed);
    }

    [Fact]
    public async Task Renewing_recovery_codes_sends_one_notice_without_the_codes()
    {
        var (secret, _) = await EnableTwoFactorAsync();

        var fresh = await Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, "password", Totp.CodeAt(secret, Now)), default);

        var notice = Assert.Single(Published<AccountNoticeEmail>(), n => n.Kind == AccountNoticeKind.RecoveryCodesRenewed);
        Assert.Equal(_user.Email, notice.Email);
        var text = System.Text.Json.JsonSerializer.Serialize(notice);
        Assert.All(fresh.RecoveryCodes, code => Assert.DoesNotContain(code, text));
    }

    [Fact]
    public async Task Failed_attempts_to_renew_share_the_limit_and_lock_even_a_good_code()
    {
        var (secret, _) = await EnableTwoFactorAsync();
        var failures = 0;
        CustomException? locked = null;
        for (var i = 0; i < 20 && locked is null; i++)
        {
            var failure = await Assert.ThrowsAnyAsync<CustomException>(() =>
                Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, "password", "000000"), default));
            failures++;
            if (failure.Code == "TOO_MANY_ATTEMPTS") locked = failure;
        }

        Assert.NotNull(locked);
        Assert.InRange(failures, 2, 10);
        var again = await Assert.ThrowsAnyAsync<CustomException>(() =>
            Regenerate.HandleAsync(new RegenerateRecoveryCodes(_user.Id, "password", Totp.CodeAt(secret, Now)), default));
        Assert.Equal("TOO_MANY_ATTEMPTS", again.Code);
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData("abcd-1234", true)]
    [InlineData("", false)]
    [InlineData("12345", false)]
    public void Renewing_recovery_codes_validation_needs_a_code(string code, bool valid) =>
        Assert.Equal(valid, new RegenerateRecoveryCodesRequestValidator().Validate(new RegenerateRecoveryCodesRequest("password-1", code)).IsValid);

    [Fact]
    public async Task Google_sign_in_skips_the_second_step()
    {
        await EnableTwoFactorAsync();

        var outcome = await _kit.Flow.ContinueAsync(_user, false, SessionMethod.Google, skipTwoFactor: true, default);

        Assert.NotNull(outcome.User);
        Assert.Equal(SessionMethod.Google, Assert.Single(_kit.SessionsRepository.Sessions).Method);
    }

    [Theory]
    [InlineData("123456", null, true)]
    [InlineData("123 456", null, true)]
    [InlineData("12345", null, false)]
    [InlineData(null, "abcd-1234", true)]
    [InlineData(null, "abcd-12", false)]
    [InlineData(null, null, false)]
    public void Second_step_validation(string? code, string? recovery, bool valid) =>
        Assert.Equal(valid, new SignInTwoFactorValidator().Validate(new SignInTwoFactor("challenge", code, recovery)).IsValid);

    // ---- sessions (package 6) ----

    [Fact]
    public async Task Sessions_list_this_device_first_with_a_masked_address()
    {
        var (_, current) = await TwoSessionsAsync();

        var list = await new GetSessionsHandler(_kit.SessionsRepository, Actions).HandleAsync(new GetSessions(_user.Id), default);

        Assert.Equal(2, list.Count);
        Assert.Equal((current, true), (list[0].Id, list[0].Current));
        Assert.Equal(("Chrome", "Windows", "desktop", "password", "83.24.•.•"),
            (list[0].Browser, list[0].Os, list[0].Device, list[0].Method, list[0].IpMasked));
    }

    [Theory]
    [InlineData("83.24.10.7", "83.24.•.•")]
    [InlineData("::ffff:83.24.10.7", "83.24.•.•")]
    [InlineData("2a02:a311:1234::1", "2a02:a311:•")]
    [InlineData("garbage", null)]
    [InlineData(null, null)]
    public void Ip_addresses_are_masked(string? address, string? masked) =>
        Assert.Equal(masked, GetSessionsHandler.MaskIp(address));

    [Fact]
    public async Task Revoking_another_device_ends_its_session_and_renews_the_stamp()
    {
        var (other, _) = await TwoSessionsAsync();
        var stamp = _user.AccessStamp;

        await new RevokeSessionHandler(Actions).HandleAsync(new RevokeSession(_user.Id, other), default);

        Assert.NotNull(_kit.SessionsRepository.Sessions.Single(s => s.Id == other).RevokedAt);
        Assert.True(_kit.RefreshTokens.Tokens.Where(t => t.FamilyId == other).All(t => t.IsRevoked));
        Assert.NotEqual(stamp, _user.AccessStamp);
        Assert.Single(Published<UserAccessChanged>());
        // This device got a token with the new stamp at once.
        Assert.Equal(_user.AccessStamp, _kit.Authenticator.Issued[^1].Stamp);
    }

    [Fact]
    public async Task This_device_and_unknown_sessions_cannot_be_revoked()
    {
        var (_, current) = await TwoSessionsAsync();
        var handler = new RevokeSessionHandler(Actions);

        await Assert.ThrowsAsync<CannotRevokeCurrentSessionException>(() => handler.HandleAsync(new RevokeSession(_user.Id, current), default));
        await Assert.ThrowsAsync<SessionNotFoundException>(() => handler.HandleAsync(new RevokeSession(_user.Id, Guid.NewGuid()), default));
    }

    [Fact]
    public async Task Revoke_others_counts_the_ended_sessions()
    {
        await TwoSessionsAsync();
        await SignInAsync();

        var result = await new RevokeOtherSessionsHandler(Actions).HandleAsync(new RevokeOtherSessions(_user.Id), default);

        Assert.Equal(2, result.Revoked);
        Assert.Single(_kit.SessionsRepository.Sessions, s => s.RevokedAt is null);
    }

    // ---- deactivation and deletion (package 7) ----

    [Fact]
    public async Task Deactivation_signs_out_everywhere_and_hides_shared_pages()
    {
        await SignInAsync();

        Assert.True(await new DeactivateAccountHandler(Actions, Lifecycle).HandleAsync(new DeactivateAccount(_user.Id, "password"), default));

        Assert.True(_user.IsDeactivated);
        Assert.All(_kit.SessionsRepository.Sessions, s => Assert.NotNull(s.RevokedAt));
        Assert.Null(_kit.Cookies.RefreshToken);
        Assert.True(Assert.Single(Published<UserAccountSuspended>()).Suspended);
        Assert.Single(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.AccountDeactivated);
    }

    [Fact]
    public async Task Signing_in_to_a_deactivated_account_offers_reactivation()
    {
        _user.Deactivate(Now);

        var outcome = await SignInAsync();

        Assert.Null(outcome.User);
        Assert.Equal(SignInStepDto.AccountDeactivated, outcome.Step!.Code);
        Assert.Empty(_kit.SessionsRepository.Sessions);
        Assert.DoesNotContain(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.NewSignIn);
        Assert.Null(_kit.Cookies.BrowserId);

        var user = await new ReactivateAccountHandler(_kit.Tickets, _kit.Accounts, Actions, _kit.Flow)
            .HandleAsync(new ReactivateAccount(outcome.Step.Reactivation!), default);

        Assert.Equal(_user.Id, user.Id);
        Assert.False(_user.IsDeactivated);
        Assert.False(Assert.Single(Published<UserAccountSuspended>()).Suspended);
        Assert.Equal(_user.Email, Assert.Single(Published<AccountNoticeEmail>(), mail => mail.Kind == AccountNoticeKind.NewSignIn).Email);
        Assert.NotNull(_kit.Cookies.BrowserId);
        Assert.NotNull(_kit.Cookies.Cookie);
    }

    [Fact]
    public async Task Deletion_waits_30_days_and_signing_in_restores_the_account()
    {
        var result = await new DeleteAccountHandler(Actions, Lifecycle, Confirmed)
            .HandleAsync(new DeleteAccount(_user.Id, "USUŃ"), default);

        Assert.Equal(("delete", Now.AddDays(30)), (result!.Action, result.DeletionAt));
        Assert.True(_user.IsDeletedBySelf);
        var notice = Assert.Single(Published<AccountNoticeEmail>());
        Assert.Equal((AccountNoticeKind.AccountDeletionScheduled, Now.AddDays(30)), (notice.Kind, notice.Date));

        var outcome = await SignInAsync();
        Assert.Equal((SignInStepDto.AccountPendingDeletion, Now.AddDays(30)), (outcome.Step!.Code, outcome.Step.DeletionAt));

        await new ReactivateAccountHandler(_kit.Tickets, _kit.Accounts, Actions, _kit.Flow)
            .HandleAsync(new ReactivateAccount(outcome.Step.Reactivation!), default);
        Assert.False(_user.IsDeleted);
    }

    [Fact]
    public async Task Deletion_without_a_fresh_confirmation_is_refused_for_every_account()
    {
        _user.MarkPasswordUnknown();
        var handler = new DeleteAccountHandler(Actions, Lifecycle, _kit.Proofs);

        await Assert.ThrowsAsync<ReauthRequiredException>(() => handler.HandleAsync(new DeleteAccount(_user.Id, "delete"), default));

        Assert.False(_user.IsDeleted);
        Assert.Empty(Published<SendAccountEmail>());
    }

    [Fact]
    public async Task An_old_deletion_link_still_deletes()
    {
        _user.MarkPasswordUnknown();
        _tokens.Valid[(ActionTokenPurpose.AccountDeletion, "t")] = _user.Id;
        var done = await new ConfirmAccountActionHandler(_tokens, _kit.Accounts, Lifecycle, _kit.UnitOfWork)
            .HandleAsync(new ConfirmAccountAction("t"), default);

        Assert.Equal("delete", done.Action);
        Assert.True(_user.IsDeletedBySelf);
    }

    [Fact]
    public async Task The_deactivation_link_deactivates()
    {
        _tokens.Valid[(ActionTokenPurpose.AccountDeactivation, "t")] = _user.Id;

        var done = await new ConfirmAccountActionHandler(_tokens, _kit.Accounts, Lifecycle, _kit.UnitOfWork)
            .HandleAsync(new ConfirmAccountAction("t"), default);

        Assert.Equal("deactivate", done.Action);
        Assert.True(_user.IsDeactivated);
    }

    [Fact]
    public async Task The_last_administrator_cannot_leave()
    {
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_user, new Role(UserRoleDictionary.Administrator));

        await Assert.ThrowsAsync<LastAdministratorException>(() =>
            new DeactivateAccountHandler(Actions, Lifecycle).HandleAsync(new DeactivateAccount(_user.Id, "password"), default));
        Assert.False(_user.IsDeactivated);
    }

    [Fact]
    public async Task A_reactivation_ticket_expires()
    {
        _user.Deactivate(Now);
        var reactivation = (await SignInAsync()).Step!.Reactivation!;
        _time.Advance(TimeSpan.FromMinutes(6));

        await Assert.ThrowsAsync<ReactivationExpiredException>(() =>
            new ReactivateAccountHandler(_kit.Tickets, _kit.Accounts, Actions, _kit.Flow).HandleAsync(new ReactivateAccount(reactivation), default));
    }

    [Theory]
    [InlineData("USUŃ", true)]
    [InlineData(" usuń ", true)]
    [InlineData("delete", true)]
    [InlineData("usun", false)]
    [InlineData("", false)]
    public void Deletion_needs_the_typed_word(string confirmation, bool valid) =>
        Assert.Equal(valid, new DeleteAccountRequestValidator().Validate(new DeleteAccountRequest(confirmation)).IsValid);

    // ---- Google (package 8) ----

    [Fact]
    public async Task Unlinking_Google_needs_a_password_on_the_account()
    {
        _user.LinkGoogle("google-1", "anna@gmail.com");
        _user.MarkPasswordUnknown();
        var handler = new UnlinkGoogleHandler(Actions, Confirmed);

        await Assert.ThrowsAsync<PasswordRequiredException>(() => handler.HandleAsync(new UnlinkGoogle(_user.Id), default));

        _user.SetPassword("hash", Now);
        await handler.HandleAsync(new UnlinkGoogle(_user.Id), default);
        Assert.Null(_user.GoogleSubject);
        await Assert.ThrowsAsync<GoogleNotLinkedException>(() => handler.HandleAsync(new UnlinkGoogle(_user.Id), default));
    }
}
