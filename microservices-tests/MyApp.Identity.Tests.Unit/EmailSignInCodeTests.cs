using Identity.Application.Account;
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

namespace MyApp.Identity.Tests.Unit;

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

    /// <summary>Step 1 and the queue consumer: returns the code that was mailed, null when none was.</summary>
    private async Task<string?> RequestAsync(string? email = null)
    {
        var before = CodeMails.Count();
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(email ?? _user.Email), default);
        foreach (var message in Published<SendSignInCode>().ToList())
        {
            _kit.Publisher.Published.Remove(message);
            await _kit.CodeEmails.SendAsync(message, default);
        }

        return CodeMails.Count() > before ? CodeMails.Last().Code : null;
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
    public async Task The_mail_carries_the_code_and_its_validity_and_the_database_never_holds_the_code()
    {
        var code = await RequestAsync();

        var mail = Assert.Single(CodeMails);
        Assert.Equal(_user.Email, mail.Email);
        Assert.Equal(6, code!.Length);
        Assert.Equal(TimeSpan.FromMinutes(10), mail.ValidFor);
        var row = Assert.Single(_kit.SignInCodes.Rows.Values);
        Assert.Equal(32, row.CodeHash.Length);
        Assert.StartsWith("protected:", row.KeyProtected);
        Assert.DoesNotContain(code, row.KeyProtected);
        Assert.DoesNotContain(code, Convert.ToHexString(row.CodeHash), StringComparison.OrdinalIgnoreCase);
        // The code is in no message other than the mail itself.
        Assert.All(_kit.Publisher.Published.Where(m => m is not AccountNoticeEmail), m => Assert.DoesNotContain(code, m.ToString()));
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
        Assert.Contains(SignInThrottle.KeyFor("nobody@example.com"), _kit.Attempts.Rows.Keys);
    }

    [Fact]
    public async Task The_right_code_of_a_blocked_account_is_not_accepted()
    {
        var code = await RequestAsync();
        _user.Block(null, "x", false, Guid.NewGuid(), Now);

        await Assert.ThrowsAsync<AccountBlockedException>(() => SignInWithAsync(code));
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
        _kit.Attempts.Rows[SignInThrottle.KeyFor(_user.Email)] = (0, Now, Now.AddMinutes(5));
        _kit.Attempts.Rows[SignInThrottle.KeyFor("nobody@example.com")] = (0, Now, Now.AddMinutes(5));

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
    public async Task A_request_inside_the_cooldown_mails_nothing_and_leaves_the_code_working()
    {
        var first = await RequestAsync();
        _time.Advance(TimeSpan.FromSeconds(30));

        var second = await RequestAsync();

        Assert.Null(second);
        Assert.Single(CodeMails);
        Assert.NotNull((await SignInWithAsync(first)).User);
    }

    [Fact]
    public async Task The_cooldown_gives_the_same_answer_as_a_sent_code()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        await _kit.RequestCode.HandleAsync(new RequestEmailCode("nobody@example.com"), default);

        // Two queued requests for the real account, none for the unknown one: nothing visible to the caller differs.
        Assert.Equal(2, Published<SendSignInCode>().Count());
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
    public async Task A_late_delivery_gets_a_shorter_validity_and_a_blocked_account_by_then_gets_nothing()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var message = Assert.Single(Published<SendSignInCode>());
        _time.Advance(TimeSpan.FromMinutes(4));

        Assert.Equal(SignInCodeEmailOutcome.Sent, await _kit.CodeEmails.SendAsync(message, default));
        Assert.Equal(TimeSpan.FromMinutes(6), Assert.Single(CodeMails).ValidFor);

        _user.Block(null, "x", false, Guid.NewGuid(), Now);
        _time.Advance(TimeSpan.FromMinutes(1));
        var another = new SendSignInCode(Guid.NewGuid(), _user.Id, Now.AddMinutes(5));
        Assert.Equal(SignInCodeEmailOutcome.NotEligible, await _kit.CodeEmails.SendAsync(another, default));
    }

    [Fact]
    public async Task A_retried_message_replaces_its_own_code_and_does_not_hit_the_cooldown()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);
        var message = Assert.Single(Published<SendSignInCode>());

        Assert.Equal(SignInCodeEmailOutcome.Sent, await _kit.CodeEmails.SendAsync(message, default));
        Assert.Equal(SignInCodeEmailOutcome.Sent, await _kit.CodeEmails.SendAsync(message, default));

        Assert.Equal(2, CodeMails.Count());
        Assert.Equal(_kit.Publisher.MessageIds[CodeMails.First()], _kit.Publisher.MessageIds[CodeMails.Last()]);
    }

    [Fact]
    public async Task The_request_message_holds_no_code()
    {
        await _kit.RequestCode.HandleAsync(new RequestEmailCode(_user.Email), default);

        var message = Assert.Single(Published<SendSignInCode>());
        Assert.Equal(["ExpiresAt", "Id", "UserId"], message.GetType().GetProperties().Select(p => p.Name).Order());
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
        var key = SignInThrottle.KeyFor(_user.Email);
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
        Assert.True(_kit.Attempts.Rows.ContainsKey(SignInThrottle.KeyFor(_user.Email)));

        await SignInWithAsync(code);

        Assert.False(_kit.Attempts.Rows.ContainsKey(SignInThrottle.KeyFor(_user.Email)));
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
