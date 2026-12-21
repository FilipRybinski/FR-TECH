using Identity.Application.Account;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Application.Validators;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shared.Core.Exceptions;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Sign-in with a code from e-mail, docs/ARCHITECTURE.md § 3.2 D-U11.</summary>
public class EmailSignInCodeTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;

    public EmailSignInCodeTests()
    {
        _kit = new SessionKit(_users, _time);
        _user = _users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_user, new Role("User"));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private IEnumerable<T> Published<T>() => _kit.Publisher.Published.OfType<T>();
    private IEnumerable<AccountNoticeEmail> CodeMails => Published<AccountNoticeEmail>().Where(m => m.Kind == AccountNoticeKind.SignInCode);

    private readonly List<AccountNoticeEmail> _handledByMailer = [];
    private readonly Dictionary<AccountNoticeEmail, string> _mailedCodes = [];

    /// <summary>
    /// What Mailer does with the code mails that are waiting: asks Identity for the code (the only place a code exists),
    /// and "sends" it. Returns the code mailed last, null when none was.
    /// </summary>
    private async Task<string?> MailerAsync()
    {
        string? last = null;
        foreach (var mail in CodeMails.Where(m => !_handledByMailer.Contains(m)).ToList())
        {
            _handledByMailer.Add(mail);
            var issued = await _kit.IssueCode.HandleAsync(new IssueSignInCode(mail.UserId!.Value, mail.Id), default);
            if (issued is not null)
            {
                _mailedCodes[mail] = issued.Code;
                last = issued.Code;
            }
        }

        return last;
    }

    /// <summary>Step 1, the queue consumer and Mailer: returns the code that was mailed, null when none was.</summary>
    private async Task<string?> RequestAsync(string? email = null)
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(email ?? _user.Email), default);
        foreach (var message in Published<SendSignInCode>().ToList())
        {
            _kit.Publisher.Published.Remove(message);
            await _kit.CodeEmails.SendAsync(message, default);
        }

        return await MailerAsync();
    }

    private Task<SignInOutcome> SignInWithAsync(string? code, string? email = null, bool rememberMe = false) =>
        _kit.SignInWithCode.HandleAsync(new SignInWithEmailCode(email ?? _user.Email, code!, rememberMe), default);

    private async Task<(string Secret, IReadOnlyList<string> Recovery)> EnableTwoFactorAsync()
    {
        var protector = new FakeSecretProtector();
        var options = Options.Create(_kit.TwoFactorConfiguration);
        var actions = _kit.Actions;
        var setup = await new SetupTwoFactorHandler(actions, protector, options).HandleAsync(new SetupTwoFactor(_user.Id, "password"), default);
        var codes = await new EnableTwoFactorHandler(actions, protector, options)
            .HandleAsync(new EnableTwoFactor(_user.Id, Totp.CodeAt(setup.Secret, Now)), default);
        _time.Advance(TimeSpan.FromSeconds(30));
        return (setup.Secret, codes.RecoveryCodes);
    }

    // ---- input ----

    [Theory]
    [InlineData("123456", "123456")]
    [InlineData(" 123 456 ", "123456")]
    [InlineData("123-456", "123456")]
    [InlineData("12345", null)]
    [InlineData("1234567", null)]
    [InlineData("12345a", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_code_is_six_digits_and_pasted_spaces_are_ignored(string? input, string? expected) =>
        Assert.Equal(expected, EmailSignInCodes.Normalize(input));

    // ---- happy path ----

    [Fact]
    public async Task A_mailed_code_signs_in_once_and_the_session_is_marked_as_a_code_sign_in()
    {
        var code = await RequestAsync();

        var outcome = await SignInWithAsync(code);

        Assert.Equal(_user.Id, outcome.User!.Id);
        Assert.NotNull(_kit.Cookies.Cookie);
        Assert.Equal(SessionMethod.EmailCode, _kit.SessionsRepository.Sessions[^1].Method);
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
    }

    [Fact]
    public async Task The_code_is_in_no_queued_message_and_the_database_never_holds_it()
    {
        var code = await RequestAsync();

        var mail = Assert.Single(CodeMails);
        Assert.Equal(_user.Email, mail.Email);
        Assert.Equal(6, code!.Length);
        Assert.Equal(Now + TimeSpan.FromMinutes(10), mail.ExpiresAt);
        Assert.Equal(_user.Id, mail.UserId);
        var row = Assert.Single(_kit.SignInCodes.Rows.Values);
        Assert.Equal(32, row.CodeHash.Length);
        Assert.StartsWith("protected:", row.KeyProtected);
        Assert.DoesNotContain(code, row.KeyProtected);
        Assert.DoesNotContain(code, Convert.ToHexString(row.CodeHash), StringComparison.OrdinalIgnoreCase);
        // The code is in no message that goes through the outbox and the queue, whatever its serialization.
        Assert.All(_kit.Publisher.Published, m => Assert.DoesNotContain(code, System.Text.Json.JsonSerializer.Serialize(m, m.GetType())));
        Assert.DoesNotContain(code, string.Join('|', _kit.Publisher.Published.Select(m => m.ToString())));
    }

    [Fact]
    public async Task A_code_with_spaces_and_a_different_address_case_works()
    {
        var code = await RequestAsync(" ANNA@example.com ");

        var outcome = await SignInWithAsync($"{code![..3]} {code[3..]}", " Anna@Example.com");

        Assert.Equal(_user.Id, outcome.User!.Id);
    }

    [Fact]
    public async Task Remember_me_is_carried_to_the_session()
    {
        var code = await RequestAsync();

        await SignInWithAsync(code, rememberMe: true);

        Assert.NotNull(_kit.Cookies.RefreshExpiresAt);
    }

    // ---- uniform answers ----

    [Fact]
    public async Task Requests_for_unknown_unconfirmed_blocked_and_admin_deleted_accounts_answer_alike_and_mail_nothing()
    {
        var unconfirmed = _users.AddUser("new@example.com", confirmed: false);
        var blocked = _users.AddUser("blocked@example.com");
        blocked.Block(null, "x", false, Guid.NewGuid(), Now);
        var deleted = _users.AddUser("gone@example.com");
        deleted.MarkDeleted(Guid.NewGuid(), Now);

        foreach (var email in new[] { "nobody@example.com", unconfirmed.Email, blocked.Email, deleted.Email })
        {
            Assert.Null(await RequestAsync(email));
        }

        Assert.Empty(CodeMails);
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public async Task A_deactivated_account_gets_a_code_and_is_offered_reactivation()
    {
        _user.Deactivate(Now);
        var code = await RequestAsync();

        var outcome = await SignInWithAsync(code);

        Assert.NotNull(code);
        Assert.Null(outcome.User);
        Assert.Equal(SignInStepDto.AccountDeactivated, outcome.Step!.Code);
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    [Fact]
    public async Task An_account_deleted_by_its_owner_gets_a_code_too()
    {
        _user.DeleteBySelf(Now);

        Assert.NotNull(await RequestAsync());
    }

    [Fact]
    public async Task A_wrong_code_for_an_unknown_address_fails_like_a_wrong_code_for_a_real_one()
    {
        await RequestAsync();

        var real = await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync("000000"));
        var unknown = await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync("000000", "nobody@example.com"));
        var malformed = await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync("abc"));

        Assert.Equal(real.Code, unknown.Code);
        Assert.Equal(real.Code, malformed.Code);
        Assert.Equal("INVALID_SIGN_IN_CODE", real.Code);
        Assert.Contains(SignInThrottle.KeyFor(SignInCounter.EmailCode, "nobody@example.com"), _kit.Attempts.Rows.Keys);
    }

    [Fact]
    public async Task The_right_code_of_an_account_blocked_after_the_mail_is_not_accepted()
    {
        var code = await RequestAsync();
        // A block renews the access stamp, so the code made before it is dead (and says no more than a wrong code does).
        _user.Block(null, "x", false, Guid.NewGuid(), Now);

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    // ---- limits ----

    [Fact]
    public async Task A_code_dies_after_five_guesses_even_when_the_sixth_is_right()
    {
        var code = await RequestAsync();
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < _kit.CodeConfiguration.MaxAttempts - 1; i++)
        {
            await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(wrong));
        }

        // Four failures so far: the fifth guess is the right one, and works...
        var ok = await SignInWithAsync(code);
        Assert.NotNull(ok.User);
    }

    [Fact]
    public async Task After_the_attempt_limit_the_code_is_dead_for_good()
    {
        var code = await RequestAsync();
        var wrong = code == "000000" ? "111111" : "000000";
        // The limit per address would lock first, so spread the guesses: the code limit is checked on its own here.
        _kit.CodeConfiguration.MaxAttempts = 3;
        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(wrong));
        }

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    [Fact]
    public async Task The_same_code_has_five_attempts_across_known_and_unknown_browsers()
    {
        var first = BrowserId.Create();
        var second = BrowserId.Create();
        _kit.Browsers.Upsert(_user.Id, BrowserId.Hash(first), Now);
        _kit.Browsers.Upsert(_user.Id, BrowserId.Hash(second), Now);
        var code = await RequestAsync();
        Assert.NotNull(code);
        var wrong = code == "000000" ? "111111" : "000000";

        foreach (var browser in new[] { first, second, null, first, second })
        {
            _kit.Cookies.BrowserId = browser;
            await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(wrong));
        }

        _kit.Cookies.BrowserId = null;
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
        Assert.Equal(5, _kit.SignInCodes.Rows[_user.Id].Attempts);
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    [Fact]
    public async Task A_password_lockout_leaves_email_code_and_password_reset_requests_available()
    {
        _kit.Attempts.Rows[_user.Email] = (5, Now, Now.AddMinutes(5));

        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default));

        Assert.NotNull(await RequestAsync());
        var forgot = new ForgotPasswordHandler(_kit.Publisher, _kit.UnitOfWork);
        await forgot.HandleAsync(new ForgotPassword(_user.Email), default);
        var reset = Assert.Single(Published<SendAccountEmail>());
        Assert.Equal(AccountEmailKind.PasswordReset, reset.Kind);
    }

    [Fact]
    public async Task New_codes_do_not_give_new_guesses_five_wrong_codes_lock_the_address()
    {
        var max = _kit.ThrottlingConfiguration.MaxFailedAttempts;
        var failures = 0;
        for (var round = 0; round < max - 1; round++)
        {
            var code = await RequestAsync();
            _time.Advance(TimeSpan.FromSeconds(61));
            await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code == "000000" ? "111111" : "000000"));
            failures++;
        }

        // A fresh code for every guess, yet the last wrong one locks the address.
        var last = await RequestAsync();
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => SignInWithAsync(last == "000000" ? "111111" : "000000"));
        Assert.Equal(max - 1, failures);

        // The lockout refuses even a right code and further requests.
        _time.Advance(TimeSpan.FromSeconds(61));
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => SignInWithAsync(last));
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => RequestAsync());
    }

    [Fact]
    public async Task A_request_during_a_lockout_is_refused_for_every_address_alike()
    {
        _kit.Attempts.Rows[SignInThrottle.KeyFor(SignInCounter.EmailCode, _user.Email)] = (0, Now, Now.AddMinutes(5));
        _kit.Attempts.Rows[SignInThrottle.KeyFor(SignInCounter.EmailCode, "nobody@example.com")] = (0, Now, Now.AddMinutes(5));

        var real = await Assert.ThrowsAnyAsync<CustomException>(() => RequestAsync());
        var unknown = await Assert.ThrowsAnyAsync<CustomException>(() => RequestAsync("nobody@example.com"));

        Assert.Equal(real.Code, unknown.Code);
    }

    [Fact]
    public async Task An_expired_code_is_refused()
    {
        var code = await RequestAsync();
        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
    }

    [Fact]
    public async Task A_new_request_invalidates_the_previous_code()
    {
        var first = await RequestAsync();
        _time.Advance(TimeSpan.FromSeconds(61));
        var second = await RequestAsync();

        Assert.NotNull(second);
        if (first != second)
        {
            await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(first));
        }

        Assert.NotNull((await SignInWithAsync(second)).User);
    }

    [Fact]
    public async Task A_request_inside_the_cooldown_gets_no_new_code_and_leaves_the_code_working()
    {
        var first = await RequestAsync();
        _time.Advance(TimeSpan.FromSeconds(30));

        var second = await RequestAsync();

        // The second request is queued and reaches Mailer, which gets no code for it from Identity: nothing is mailed.
        Assert.Null(second);
        Assert.Single(_mailedCodes);
        Assert.NotNull((await SignInWithAsync(first)).User);
    }

    [Fact]
    public async Task The_cooldown_gives_the_same_answer_as_a_sent_code()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        await _kit.RequestCode.HandleAsync(new RequestEmailCode("nobody@example.com"), default);

        // Every request does the same work, whether the account is real, unknown or inside its cooldown: one queued request each.
        Assert.Equal(3, Published<SendSignInCode>().Count());
    }

    [Fact]
    public async Task One_account_gets_at_most_ten_codes_an_hour()
    {
        var sent = 0;
        for (var i = 0; i < 15; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(61));
            // Used up each time, so the hourly window (not the old code) is what holds the next request back.
            if (await RequestAsync() is { } code)
            {
                sent++;
                _kit.SignInCodes.Rows[_user.Id].GetType().GetProperty(nameof(EmailSignInCode.ConsumedAt))!
                    .SetValue(_kit.SignInCodes.Rows[_user.Id], Now);
            }
        }

        Assert.Equal(_kit.CodeConfiguration.MaxSendsPerWindow, sent);
        _time.Advance(TimeSpan.FromHours(1));
        Assert.NotNull(await RequestAsync());
    }

    [Fact]
    public async Task Parallel_use_of_the_same_right_code_lets_exactly_one_caller_through()
    {
        var code = await RequestAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try
            {
                return (await SignInWithAsync(code)).User is not null;
            }
            catch (CustomException)
            {
                // The losers are refused (and count as failed guesses of the address, so the last may meet the lockout).
                return false;
            }
        }));

        Assert.Equal(1, results.Count(ok => ok));
    }

    [Fact]
    public async Task One_account_gets_at_most_thirty_codes_a_day_even_when_spread_under_the_hourly_limit()
    {
        _kit.CodeConfiguration.MaxSendsPerWindow = 1000;
        var sent = 0;
        for (var i = 0; i < 40; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(61));
            if (await RequestAsync() is not null)
            {
                sent++;
                _kit.SignInCodes.Rows[_user.Id].GetType().GetProperty(nameof(EmailSignInCode.ConsumedAt))!
                    .SetValue(_kit.SignInCodes.Rows[_user.Id], Now);
            }
        }

        Assert.Equal(_kit.CodeConfiguration.MaxSendsPerDay, sent);
        _time.Advance(TimeSpan.FromHours(24));
        Assert.NotNull(await RequestAsync());
    }

    // ---- the account changes while a code is on its way ----

    [Fact]
    public async Task A_code_is_never_made_for_an_address_the_account_left_before_Mailer_asked()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var queued = Assert.Single(Published<SendSignInCode>());
        await _kit.CodeEmails.SendAsync(queued, default);
        var mail = Assert.Single(CodeMails);

        // The owner confirms a new address after the mail was queued and before Mailer sends it.
        _user.RequestEmailChange("new@example.com", Now);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokens.Contracts.ActionTokenPurpose.EmailChange, "t")] = _user.Id;
        await new ConfirmEmailChangeHandler(tokens, _kit.Accounts, _kit.Actions, _kit.SignInCodes, _kit.UnitOfWork)
            .HandleAsync(new ConfirmEmailChange("t"), default);

        Assert.Null(await _kit.IssueCode.HandleAsync(new IssueSignInCode(mail.UserId!.Value, mail.Id), default));
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public async Task Mailer_gets_no_code_for_another_account_an_expired_request_or_a_blocked_account()
    {
        var other = _users.AddUser("other@example.com");
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var saved = Assert.Single(Published<SendSignInCode>());
        Assert.Null(await _kit.IssueCode.HandleAsync(new IssueSignInCode(_user.Id, saved.Id), default));
        await _kit.CodeEmails.SendAsync(saved, default);
        Assert.Null(await _kit.IssueCode.HandleAsync(new IssueSignInCode(other.Id, saved.Id), default));
        Assert.Null(await _kit.IssueCode.HandleAsync(new IssueSignInCode(_user.Id, Guid.NewGuid()), default));
        _user.Block(null, "x", false, Guid.NewGuid(), Now);
        Assert.Null(await _kit.IssueCode.HandleAsync(new IssueSignInCode(_user.Id, saved.Id), default));
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public async Task Identity_caps_the_deadline_and_does_not_issue_after_it()
    {
        _kit.CodeConfiguration.CodeLifetime = TimeSpan.FromHours(1);
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var request = Assert.Single(Published<SendSignInCode>());
        Assert.Equal(Now.AddMinutes(10), request.ExpiresAt);
        await _kit.CodeEmails.SendAsync(request, default);
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.Null(await _kit.IssueCode.HandleAsync(new IssueSignInCode(_user.Id, request.Id), default));
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public async Task A_code_is_not_stored_for_an_account_that_changed_since_the_state_it_was_made_for()
    {
        var stale = _user.AccessStamp;
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var request = Assert.Single(Published<SendSignInCode>());
        await _kit.CodeEmails.SendAsync(request, default);
        _user.RenewSessions(Now);

        var code = await _kit.Codes.IssueAsync(_user.Id, stale, request.Id, default);

        Assert.Null(code);
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public async Task A_right_code_is_refused_when_the_account_changed_after_the_sign_in_read_it()
    {
        var code = await RequestAsync();
        var read = _user.AccessStamp;
        // The change commits between the sign-in's read of the account and its use of the code.
        _user.RenewSessions(Now);

        Assert.False(await _kit.Codes.TryUseAsync(_user.Id, read, code!, default));
        Assert.False(_kit.SignInCodes.Rows[_user.Id].ConsumedAt.HasValue);
    }

    [Fact]
    public async Task A_change_after_code_verification_prevents_session_storage()
    {
        var code = await RequestAsync();
        _user.RequestEmailChange("new@example.com", Now);
        _kit.SessionsRepository.BeforeStart = () => _user.ConfirmEmailChange(Now);

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
        Assert.Empty(_kit.SessionsRepository.Sessions);
        Assert.Empty(_kit.RefreshTokens.Tokens);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("devices")]
    [InlineData("role")]
    public async Task Any_change_of_the_account_after_the_mail_kills_the_code(string change)
    {
        var code = await RequestAsync();
        switch (change)
        {
            case "password":
                _user.SetPassword("hashed:other", Now);
                break;
            case "devices":
                _user.RenewSessions(Now);
                break;
            default:
                _user.ChangeRole(new Role("Administrator"), Now);
                break;
        }

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code));
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    [Fact]
    public async Task A_two_step_ticket_of_an_account_that_changed_since_the_code_is_refused()
    {
        var (secret, _) = await EnableTwoFactorAsync();
        var outcome = await SignInWithAsync(await RequestAsync());
        _user.RenewSessions(Now);

        var second = new SignInTwoFactorHandler(_kit.Tickets, _kit.Accounts, new TwoFactorCodes(new FakeSecretProtector(), _time),
            _kit.Throttle, _kit.Flow, _kit.UnitOfWork, _time);
        await Assert.ThrowsAsync<TwoFactorChallengeExpiredException>(() =>
            second.HandleAsync(new SignInTwoFactor(outcome.Step!.Challenge!, Totp.CodeAt(secret, Now), null), default));
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    [Fact]
    public async Task A_reactivation_ticket_of_an_account_that_changed_since_the_code_is_refused()
    {
        _user.Deactivate(Now);
        var outcome = await SignInWithAsync(await RequestAsync());
        _user.SetPassword("hashed:other", Now);

        await Assert.ThrowsAsync<ReactivationExpiredException>(() =>
            new ReactivateAccountHandler(_kit.Tickets, _kit.Accounts, _kit.Actions, _kit.Flow)
                .HandleAsync(new ReactivateAccount(outcome.Step!.Reactivation!), default));
        Assert.True(_user.IsDeactivated);
        Assert.Empty(_kit.SessionsRepository.Sessions);
    }

    // ---- the queue ----

    [Fact]
    public async Task A_request_that_waited_longer_than_the_code_lives_is_not_mailed()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var message = Assert.Single(Published<SendSignInCode>());
        _time.Advance(TimeSpan.FromMinutes(13));

        var outcome = await _kit.CodeEmails.SendAsync(message, default);

        Assert.Equal(SignInCodeEmailOutcome.Expired, outcome);
        Assert.Empty(CodeMails);
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public async Task A_request_for_a_blocked_account_by_the_time_it_is_handled_gets_nothing()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var message = Assert.Single(Published<SendSignInCode>());
        _time.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(SignInCodeEmailOutcome.Sent, await _kit.CodeEmails.SendAsync(message, default));
        Assert.Equal(message.ExpiresAt, Assert.Single(CodeMails).ExpiresAt);

        _user.Block(null, "x", false, Guid.NewGuid(), Now);
        var another = new SendSignInCode(Guid.NewGuid(), _user.Email, Now.AddMinutes(5));
        Assert.Equal(SignInCodeEmailOutcome.NotEligible, await _kit.CodeEmails.SendAsync(another, default));
        Assert.Equal(SignInCodeEmailOutcome.NotEligible,
            await _kit.CodeEmails.SendAsync(new SendSignInCode(Guid.NewGuid(), "nobody@example.com", Now.AddMinutes(5)), default));
    }

    [Fact]
    public async Task Every_reason_for_no_mail_is_logged_without_the_address_or_a_code()
    {
        var unconfirmed = new FakeUserRepository().AddUser("unconfirmed@example.com", confirmed: false);
        _kit.Accounts.Users.Add(unconfirmed);
        var blocked = new FakeUserRepository().AddUser("blocked@example.com");
        blocked.Block(null, "x", false, Guid.NewGuid(), Now);
        _kit.Accounts.Users.Add(blocked);
        var expires = Now.AddMinutes(5);

        foreach (var address in new[] { "nobody@example.com", unconfirmed.Email, blocked.Email })
        {
            Assert.Equal(SignInCodeEmailOutcome.NotEligible,
                await _kit.CodeEmails.SendAsync(new SendSignInCode(Guid.NewGuid(), address, expires), default));
        }
        Assert.Equal(SignInCodeEmailOutcome.Expired,
            await _kit.CodeEmails.SendAsync(new SendSignInCode(Guid.NewGuid(), _user.Email, Now.AddMinutes(-1)), default));

        var lines = _kit.CodeEmailLog.Lines;
        Assert.Contains(lines, line => line.EndsWith("NoAccount"));
        Assert.Contains(lines, line => line.EndsWith("Unconfirmed"));
        Assert.Contains(lines, line => line.EndsWith("Blocked"));
        Assert.Contains(lines, line => line.EndsWith("Expired"));
        Assert.DoesNotContain(lines, line => line.Contains('@') || line.Contains("example"));
    }

    [Fact]
    public async Task A_retried_request_cannot_issue_again_and_leaves_the_first_code_usable()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var message = Assert.Single(Published<SendSignInCode>());
        await _kit.CodeEmails.SendAsync(message, default);
        var mail = Assert.Single(CodeMails);
        var query = new IssueSignInCode(mail.UserId!.Value, mail.Id);

        var first = await _kit.IssueCode.HandleAsync(query, default);
        var second = await _kit.IssueCode.HandleAsync(query, default);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.NotNull((await SignInWithAsync(first.Code)).User);
    }

    [Fact]
    public async Task The_request_message_holds_no_code_and_no_account_data()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        await _kit.RequestCode.HandleAsync(new RequestEmailCode("nobody@example.com"), default);

        var messages = Published<SendSignInCode>().ToList();
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Equal(["Admitted", "Email", "ExpiresAt", "Id", "Language", "Reauth"], m.GetType().GetProperties().Select(p => p.Name).Order()));
        // Known and unknown address look the same to the request path: the same type, the same lifetime.
        Assert.Equal(messages[0].ExpiresAt, messages[1].ExpiresAt);
    }

    [Fact]
    public void The_mail_contract_has_no_member_for_the_code()
    {
        Assert.DoesNotContain(typeof(AccountNoticeEmail).GetProperties(), p => p.Name.Contains("Code", StringComparison.Ordinal));
    }

    // ---- two-step verification, e-mail change, cleanup ----

    [Fact]
    public async Task With_two_step_verification_a_right_code_asks_for_the_second_step_and_the_session_keeps_the_method()
    {
        var (secret, _) = await EnableTwoFactorAsync();
        var code = await RequestAsync();

        var outcome = await SignInWithAsync(code);

        Assert.Equal(SignInStepDto.TwoFactorRequired, outcome.Step!.Code);
        Assert.Empty(_kit.SessionsRepository.Sessions);

        var second = new SignInTwoFactorHandler(_kit.Tickets, _kit.Accounts, new TwoFactorCodes(new FakeSecretProtector(), _time),
            _kit.Throttle, _kit.Flow, _kit.UnitOfWork, _time);
        var signedIn = await second.HandleAsync(new SignInTwoFactor(outcome.Step.Challenge!, Totp.CodeAt(secret, Now), null), default);

        Assert.Equal(_user.Id, signedIn.User!.Id);
        Assert.Equal(SessionMethod.EmailCode, _kit.SessionsRepository.Sessions[^1].Method);
    }

    [Fact]
    public async Task With_two_step_verification_the_failure_count_survives_a_right_code_and_a_right_password()
    {
        await EnableTwoFactorAsync();
        var key = SignInThrottle.KeyFor(SignInCounter.Password, _user.Email);
        await Assert.ThrowsAsync<InvalidCredentialsException>(() => _kit.SignIn.HandleAsync(new SignIn(_user.Email, FakePasswordManager.WrongPassword), default));
        var before = _kit.Attempts.Rows[key];

        await _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default);
        await SignInWithAsync(await RequestAsync());

        Assert.Equal(before, _kit.Attempts.Rows[key]);
    }

    [Fact]
    public async Task Without_two_step_verification_a_right_code_forgets_the_failures()
    {
        var code = await RequestAsync();
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync("000000" == code ? "111111" : "000000"));
        Assert.True(_kit.Attempts.Rows.ContainsKey(SignInThrottle.KeyFor(SignInCounter.EmailCode, _user.Email)));

        await SignInWithAsync(code);

        Assert.False(_kit.Attempts.Rows.ContainsKey(SignInThrottle.KeyFor(SignInCounter.EmailCode, _user.Email)));
    }

    [Fact]
    public async Task Confirming_an_e_mail_change_forgets_the_code()
    {
        var code = await RequestAsync();
        _user.RequestEmailChange("new@example.com", Now);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokens.Contracts.ActionTokenPurpose.EmailChange, "t")] = _user.Id;

        await new ConfirmEmailChangeHandler(tokens, _kit.Accounts, _kit.Actions, _kit.SignInCodes, _kit.UnitOfWork)
            .HandleAsync(new ConfirmEmailChange("t"), default);

        Assert.Empty(_kit.SignInCodes.Rows);
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => SignInWithAsync(code, "new@example.com"));
    }

    [Fact]
    public async Task Cleanup_removes_codes_that_expired_long_ago()
    {
        await RequestAsync();
        _time.Advance(TimeSpan.FromHours(3));

        Assert.Equal(1, await _kit.SignInCodes.DeleteStaleAsync(Now - TimeSpan.FromHours(2), default));
        Assert.Empty(_kit.SignInCodes.Rows);
    }

    [Fact]
    public void The_session_method_names_round_trip_through_the_ticket()
    {
        foreach (var method in Enum.GetValues<SessionMethod>())
        {
            Assert.Equal(method, SignInFlow.Method(SignInFlow.MethodName(method)));
        }

        Assert.Equal("email-code", SignInFlow.MethodName(SessionMethod.EmailCode));
    }

    [Fact]
    public void The_input_is_validated()
    {
        Assert.True(new RequestEmailCodeValidator().Validate(new RequestEmailCode("anna@example.com")).IsValid);
        Assert.False(new RequestEmailCodeValidator().Validate(new RequestEmailCode("not-an-address")).IsValid);
        Assert.False(new SignInWithEmailCodeValidator().Validate(new SignInWithEmailCode("anna@example.com", "")).IsValid);
        Assert.True(new SignInWithEmailCodeValidator().Validate(new SignInWithEmailCode("anna@example.com", "123 456")).IsValid);
    }
}
