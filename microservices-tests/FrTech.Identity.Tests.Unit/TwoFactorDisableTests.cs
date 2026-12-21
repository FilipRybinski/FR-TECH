using Identity.Application.Account;
using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shared.Core.Access;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// D1: switching two-step verification off after a delay. Fakes with the rules of the SQL (one pending request per account);
/// synthetic data; the secrets of the links are created and read the same way Mailer does.
/// </summary>
public class TwoFactorDisableTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;
    private readonly TwoFactorDisableConfiguration _config = new() { Enabled = true };
    private string _secret = string.Empty;

    public TwoFactorDisableTests()
    {
        _kit = new SessionKit(_users, _time);
        _kit.Links.DisableTwoFactorUrl = "https://fr-tech.pl/disable-two-factor";
        _kit.Links.NotMeUrl = "https://fr-tech.pl/not-me";
        _user = _users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_user, new Role("User"));
        _user.MarkPasswordKnown();
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private FakeTwoFactorDisableRepository Requests => _kit.DisableRequests;
    private IOptions<TwoFactorDisableConfiguration> Options_ => Options.Create(_config);

    private async Task EnableTwoFactorAsync()
    {
        var protector = new FakeSecretProtector();
        var options = Options.Create(_kit.TwoFactorConfiguration);
        var actions = _kit.Actions;
        var setup = await new SetupTwoFactorHandler(actions, protector, options).HandleAsync(new SetupTwoFactor(_user.Id, "password"), default);
        await new EnableTwoFactorHandler(actions, protector, options)
            .HandleAsync(new EnableTwoFactor(_user.Id, Totp.CodeAt(setup.Secret, Now)), default);
        _secret = setup.Secret;
        _time.Advance(TimeSpan.FromSeconds(30));
    }

    private SignInTwoFactorHandler Second() => new(_kit.Tickets, _kit.Accounts, new TwoFactorCodes(new FakeSecretProtector(), _time),
        _kit.Throttle, _kit.Flow, _kit.UnitOfWork, _time);

    private async Task SignInWithSecondStepAsync()
    {
        var first = await _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default);
        await Second().HandleAsync(new SignInTwoFactor(first.Step!.Challenge!, Totp.CodeAt(_secret, Now), null), default);
        _time.Advance(TimeSpan.FromSeconds(30));
    }

    private TwoFactorDisableLinkMails Mails() =>
        new(_kit.Accounts, Requests, _kit.Publisher, _kit.UnitOfWork, Options_, _time, NullLogger<TwoFactorDisableLinkMails>.Instance);

    private IssueTwoFactorDisableLinkHandler Issuer() =>
        new(Requests, _kit.Accounts, _kit.UnitOfWork, Options_, Options.Create(_kit.Links), _time);

    private StartTwoFactorDisableHandler Starter(IRequestClient? client = null) =>
        new(Requests, _kit.Accounts, _kit.Browsers, _kit.Sessions, _kit.Throttle, _kit.Passwords, _kit.Publisher, _kit.UnitOfWork, Options_, _time,
            client);

    private ValidateTwoFactorDisableHandler Checker() =>
        new(Requests, _kit.Accounts, _kit.Browsers, _kit.Sessions, Options_, _time);

    private TwoFactorDisableExecutor Executor(IUnitOfWork? unitOfWork = null) =>
        new(Requests, _kit.Accounts, _kit.SessionsRepository, _kit.Publisher, unitOfWork ?? _kit.UnitOfWork, Options_, _time,
            NullLogger<TwoFactorDisableExecutor>.Instance);

    /// <summary>Fails the first transaction it is asked for with a made-up error, then behaves like the real one.</summary>
    private sealed class FailsOnceUnitOfWork(IUnitOfWork inner) : IUnitOfWork
    {
        private bool _failed;

        public Task SaveChangesAsync(CancellationToken cancellationToken) => inner.SaveChangesAsync(cancellationToken);

        public Task<bool> TryExecuteInTransactionAsync(Func<CancellationToken, Task<bool>> work, CancellationToken cancellationToken) =>
            inner.TryExecuteInTransactionAsync(work, cancellationToken);

        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
        {
            if (_failed)
            {
                return inner.ExecuteInTransactionAsync(work, cancellationToken);
            }

            _failed = true;
            throw new InvalidOperationException("made-up database failure");
        }
    }

    /// <summary>The mailbox mail as Mailer would send it: the link row, then the secret asked from Identity.</summary>
    private async Task<string> ProofTokenAsync()
    {
        Assert.True(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
        var mail = _kit.Publisher.Published.OfType<AccountNoticeEmail>().Last(m => m.Kind == AccountNoticeKind.TwoFactorDisableLink);
        var delivery = await Issuer().HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default);
        Assert.NotNull(delivery);
        Assert.StartsWith("https://fr-tech.pl/disable-two-factor#token=", delivery.Url);
        return delivery.Url[(delivery.Url.IndexOf('=') + 1)..];
    }

    private async Task<TwoFactorDisablePendingDto> StartAsync(string? password = "password")
    {
        var token = await ProofTokenAsync();
        var status = await Starter().HandleAsync(new StartTwoFactorDisable(token, password), default);
        return Assert.IsType<TwoFactorDisablePendingDto>(status.Pending);
    }

    private async Task TrustThisBrowserAsync()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();
    }

    private IEnumerable<AccountNoticeEmail> Notices(AccountNoticeKind kind) =>
        _kit.Publisher.Published.OfType<AccountNoticeEmail>().Where(m => m.Kind == kind);

    // ----- W1, Z2, P3: who gets which delay ------------------------------------------------------------------------------

    [Fact]
    public async Task Password_and_a_trusted_browser_give_the_short_delay()
    {
        await TrustThisBrowserAsync();
        var pending = await StartAsync();
        Assert.Equal("trusted", pending.Mode);
        Assert.Equal(Now + TimeSpan.FromHours(72), pending.DeadlineAt);
    }

    [Fact]
    public async Task The_check_tells_a_trusted_browser_upfront_and_changes_nothing()
    {
        await TrustThisBrowserAsync();
        var token = await ProofTokenAsync();

        var check = await Checker().HandleAsync(new ValidateTwoFactorDisable(token), default);
        Assert.Equal(new TwoFactorDisableCheckDto(true, true), check);
        // Read only: the link still starts the request afterwards.
        Assert.Equal("trusted", (await Starter().HandleAsync(new StartTwoFactorDisable(token, "password"), default)).Pending!.Mode);
    }

    [Fact]
    public async Task The_check_calls_an_unknown_browser_and_a_passwordless_account_untrusted()
    {
        await TrustThisBrowserAsync();
        var token = await ProofTokenAsync();
        _kit.Cookies.BrowserId = BrowserId.Create();
        Assert.False((await Checker().HandleAsync(new ValidateTwoFactorDisable(token), default)).TrustedBrowser);

        _user.MarkPasswordUnknown();
        Assert.Equal(new TwoFactorDisableCheckDto(false, false), await Checker().HandleAsync(new ValidateTwoFactorDisable(token), default));
    }

    [Fact]
    public async Task The_check_refuses_a_link_that_does_not_work_and_a_switched_off_feature()
    {
        await EnableTwoFactorAsync();
        var token = await ProofTokenAsync();
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Checker().HandleAsync(new ValidateTwoFactorDisable("nope"), default));
        _config.Enabled = false;
        await Assert.ThrowsAsync<TwoFactorDisableUnavailableException>(() => Checker().HandleAsync(new ValidateTwoFactorDisable(token), default));
    }

    [Fact]
    public async Task A_browser_that_is_not_trusted_for_the_account_gets_the_long_delay()
    {
        await EnableTwoFactorAsync(); // enabled, but no second-step sign-in in this browser
        var pending = await StartAsync();
        Assert.Equal("untrusted", pending.Mode);
        Assert.Equal(Now + TimeSpan.FromDays(14), pending.DeadlineAt);
    }

    [Fact]
    public async Task Another_browsers_cookie_counts_as_unknown_even_when_a_trusted_browser_exists()
    {
        await TrustThisBrowserAsync();
        _kit.Cookies.BrowserId = BrowserId.Create(); // Z2: the request comes from a different browser
        var pending = await StartAsync();
        Assert.Equal("untrusted", pending.Mode);
    }

    [Fact]
    public async Task Without_the_password_the_delay_is_long_even_from_a_trusted_browser()
    {
        await TrustThisBrowserAsync();
        Assert.Equal("untrusted", (await StartAsync(password: null)).Mode);
    }

    [Fact]
    public async Task An_account_without_a_password_always_waits_the_long_delay()
    {
        await TrustThisBrowserAsync();
        _user.MarkPasswordUnknown();
        Assert.Equal("untrusted", (await StartAsync(password: "password")).Mode);
    }

    [Fact]
    public async Task A_wrong_password_is_refused_and_the_mailbox_link_stays_usable()
    {
        await TrustThisBrowserAsync();
        var token = await ProofTokenAsync();
        await Assert.ThrowsAsync<InvalidPasswordException>(() =>
            Starter().HandleAsync(new StartTwoFactorDisable(token, FakePasswordManager.WrongPassword), default));
        Assert.Empty(Requests.Requests);
        var status = await Starter().HandleAsync(new StartTwoFactorDisable(token, "password"), default);
        Assert.NotNull(status.Pending);
    }

    [Fact]
    public async Task A_later_trusted_request_does_not_shorten_an_untrusted_one()
    {
        await EnableTwoFactorAsync();
        var untrusted = await StartAsync(password: null);
        _time.Advance(TimeSpan.FromHours(1));
        // The browser becomes trusted (without the second step of a sign-in, which would cancel the request) and asks again.
        _kit.Cookies.BrowserId ??= BrowserId.Create();
        var hash = _kit.Sessions.CurrentBrowserHash()!;
        _kit.Browsers.Upsert(_user.Id, hash, Now);
        _kit.Browsers.Trust(_user.Id, hash, null, Now);
        var token = await ProofTokenAsyncAllowingPending();
        var again = await Starter().HandleAsync(new StartTwoFactorDisable(token, "password"), default);
        Assert.Equal("untrusted", again.Pending!.Mode);
        Assert.Equal(untrusted.RequestedAt + TimeSpan.FromDays(14), again.Pending.DeadlineAt);
    }

    // ----- W1: the mailbox link ------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_mailbox_link_works_once_and_for_15_minutes_only()
    {
        await EnableTwoFactorAsync();
        var expired = await ProofTokenAsync();
        _time.Advance(TimeSpan.FromMinutes(16));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Starter().HandleAsync(new StartTwoFactorDisable(expired, null), default));

        _time.Advance(TimeSpan.FromMinutes(2));
        var fresh = await ProofTokenAsync();
        await Starter().HandleAsync(new StartTwoFactorDisable(fresh, null), default);
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Starter().HandleAsync(new StartTwoFactorDisable(fresh, null), default));
    }

    [Fact]
    public async Task Only_the_hash_of_the_link_is_stored()
    {
        await EnableTwoFactorAsync();
        var token = await ProofTokenAsync();
        var link = Assert.Single(Requests.Links);
        Assert.Equal(TwoFactorDisableSecrets.Hash(token), link.SecretHash);
        Assert.DoesNotContain(token, string.Join('|', _kit.Publisher.Published.Select(m => m.ToString())));
        Assert.DoesNotContain(_kit.Publisher.Published.OfType<AccountNoticeEmail>(), m => m.ToString()!.Contains(token));
    }

    [Fact]
    public async Task An_unknown_or_ineligible_address_gets_no_mail_and_a_second_request_within_a_minute_is_dropped()
    {
        await EnableTwoFactorAsync();
        Assert.False(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), "nobody@example.com"), default));
        Assert.True(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
        Assert.False(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableLink));
    }

    [Fact]
    public async Task A_retried_queue_message_makes_one_mail()
    {
        await EnableTwoFactorAsync();
        var id = Guid.NewGuid();
        Assert.True(await Mails().SendAsync(new SendTwoFactorDisableLink(id, _user.Email), default));
        Assert.False(await Mails().SendAsync(new SendTwoFactorDisableLink(id, _user.Email), default));
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableLink));
    }

    [Fact]
    public async Task An_account_without_two_step_verification_gets_no_mailbox_mail()
    {
        Assert.False(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
    }

    // ----- Flag off ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task With_the_flag_off_nothing_can_be_requested_and_the_executor_is_idle()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync();
        _config.Enabled = false;
        await Assert.ThrowsAsync<TwoFactorDisableUnavailableException>(() =>
            new RequestTwoFactorDisableLinkHandler(_kit.Publisher, _kit.UnitOfWork, Options_)
                .HandleAsync(new RequestTwoFactorDisableLink(_user.Email), default));
        await Assert.ThrowsAsync<TwoFactorDisableUnavailableException>(() =>
            Starter().HandleAsync(new StartTwoFactorDisable("x", null), default));
        _time.Advance(TimeSpan.FromDays(30));
        Assert.Equal(0, await Executor().RunAsync(default));
        Assert.True(_user.IsTwoFactorEnabled);
        Assert.True(Requests.Requests.Single(r => r.Id == pending.Id).IsPending);
    }

    // ----- W4 / P1 / W5 --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_second_request_changes_neither_the_deadline_nor_the_mails()
    {
        await EnableTwoFactorAsync();
        var first = await StartAsync();
        _time.Advance(TimeSpan.FromHours(5));
        var token = await ProofTokenAsyncAllowingPending();
        var second = await Starter().HandleAsync(new StartTwoFactorDisable(token, null), default);
        Assert.Equal(first.DeadlineAt, second.Pending!.DeadlineAt);
        Assert.Equal(first.Id, second.Pending.Id);
        Assert.Single(Requests.Requests);
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableStarted));
    }

    /// <summary>A link made while a request waits cannot be issued by Mailer; one made before can still be used.</summary>
    private async Task<string> ProofTokenAsyncAllowingPending()
    {
        var link = new TwoFactorDisableLink(Guid.NewGuid(), _user.Id, TwoFactorDisableLinkKind.MailboxProof, null, Now);
        Requests.Add(link);
        var token = TwoFactorDisableSecrets.NewToken();
        link.Issue(TwoFactorDisableSecrets.Hash(token), Now, TimeSpan.FromMinutes(15));
        return await Task.FromResult(token);
    }

    [Fact]
    public async Task The_request_and_its_mail_are_written_by_one_save()
    {
        await EnableTwoFactorAsync();
        _kit.Publisher.Transactional = true;
        var token = await ProofTokenForTransactionalPublisherAsync();
        var saves = _kit.UnitOfWork.Saves;
        _kit.Publisher.Pending.Clear();
        await Starter().HandleAsync(new StartTwoFactorDisable(token, null), default);
        Assert.Equal(saves + 1, _kit.UnitOfWork.Saves);
        Assert.Single(_kit.Publisher.Pending.OfType<AccountNoticeEmail>(), m => m.Kind == AccountNoticeKind.TwoFactorDisableStarted);
        Assert.Single(Requests.Requests);
    }

    private async Task<string> ProofTokenForTransactionalPublisherAsync()
    {
        Assert.True(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
        var link = Assert.Single(Requests.Links);
        var delivery = await Issuer().HandleAsync(new IssueTwoFactorDisableLink(link.Id), default);
        return delivery!.Url[(delivery.Url.IndexOf('=') + 1)..];
    }

    [Fact]
    public async Task The_started_mail_names_the_browser_that_made_the_request_when_it_is_known()
    {
        await EnableTwoFactorAsync();
        var token = await ProofTokenAsync();
        await Starter(new FakeRequestClient()).HandleAsync(new StartTwoFactorDisable(token, "password"), default);

        var mail = Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableStarted));
        Assert.Equal("Chrome", mail.Browser);
        Assert.Equal("Windows", mail.Os);
    }

    [Fact]
    public async Task The_started_mail_has_no_browser_when_the_user_agent_is_not_recognised()
    {
        await EnableTwoFactorAsync();
        var token = await ProofTokenAsync();
        await Starter(new FakeRequestClient { UserAgent = "curl/8" }).HandleAsync(new StartTwoFactorDisable(token, "password"), default);

        var mail = Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableStarted));
        Assert.Null(mail.Browser);
        Assert.Null(mail.Os);
    }

    [Fact]
    public async Task A_notice_of_a_change_names_the_browser_only_when_a_request_made_it()
    {
        var withBrowser = Requests;
        await TwoFactorDisableRules.QueueNoticeWithNotMeAsync(withBrowser, _kit.Publisher, _user, AccountNoticeKind.PasswordChanged, _time.GetUtcNow().UtcDateTime,
            null, null, default, new FakeRequestClient());
        await TwoFactorDisableRules.QueueNoticeWithNotMeAsync(withBrowser, _kit.Publisher, _user, AccountNoticeKind.TwoFactorDisableExecuted, _time.GetUtcNow().UtcDateTime,
            null, null, default);

        var changed = Assert.Single(Notices(AccountNoticeKind.PasswordChanged));
        Assert.Equal(("Chrome", "Windows"), (changed.Browser, changed.Os));
        var executed = Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableExecuted));
        Assert.Null(executed.Browser);
        Assert.Null(executed.Os);
    }

    [Fact]
    public async Task The_started_mail_carries_the_deadline_and_a_not_me_link_of_its_own()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync();
        var mail = Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableStarted));
        Assert.Equal(pending.DeadlineAt, mail.Date);
        var link = Requests.Links.Single(l => l.Kind == TwoFactorDisableLinkKind.NotMe);
        Assert.Equal(link.Id, mail.Id);
        Assert.Equal(pending.Id, link.RequestId);
        var delivery = await Issuer().HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default);
        Assert.StartsWith("https://fr-tech.pl/not-me#token=", delivery!.Url);
        Assert.Equal(Now + TimeSpan.FromDays(7), delivery.ExpiresAt);
    }

    // ----- P2 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_new_request_waits_24_hours_after_a_cancel()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        await new CancelTwoFactorDisableHandler(Requests, _kit.Accounts, _kit.UnitOfWork, _time).HandleAsync(new CancelTwoFactorDisable(_user.Id), default);
        _time.Advance(TimeSpan.FromMinutes(5));
        var token = await ProofTokenAsync();
        await Assert.ThrowsAsync<TwoFactorDisableCooldownException>(() => Starter().HandleAsync(new StartTwoFactorDisable(token, null), default));
        _time.Advance(TimeSpan.FromHours(24));
        var again = await ProofTokenAsync();
        Assert.NotNull((await Starter().HandleAsync(new StartTwoFactorDisable(again, null), default)).Pending);
    }

    [Fact]
    public async Task At_most_three_requests_in_30_days()
    {
        await EnableTwoFactorAsync();
        for (var i = 0; i < 3; i++)
        {
            await StartAsync();
            await new CancelTwoFactorDisableHandler(Requests, _kit.Accounts, _kit.UnitOfWork, _time).HandleAsync(new CancelTwoFactorDisable(_user.Id), default);
            _time.Advance(TimeSpan.FromHours(25));
        }

        var token = await ProofTokenAsync();
        await Assert.ThrowsAsync<TwoFactorDisableCooldownException>(() => Starter().HandleAsync(new StartTwoFactorDisable(token, null), default));
        _time.Advance(TimeSpan.FromDays(31));
        var later = await ProofTokenAsync();
        Assert.NotNull((await Starter().HandleAsync(new StartTwoFactorDisable(later, null), default)).Pending);
    }

    // ----- W2 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_second_step_sign_in_cancels_the_request()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        await SignInWithSecondStepAsync();
        var request = Assert.Single(Requests.Requests);
        Assert.Equal((TwoFactorDisableState.Cancelled, TwoFactorDisableRequest.Reasons.SecondStep), (request.State, request.CancelReason));
    }

    [Fact]
    public async Task A_password_only_step_does_not_cancel_the_request()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        var first = await _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default);
        Assert.NotNull(first.Step?.Challenge);
        Assert.True(Assert.Single(Requests.Requests).IsPending);
    }

    [Fact]
    public async Task Deactivating_the_account_cancels_the_request()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        var lifecycle = new AccountLifecycle(_kit.Actions, null!, _kit.Sessions, Requests,
            Options.Create(new AdministrationConfiguration()));
        await lifecycle.DeactivateAsync(_user, fromThisBrowser: false, default);
        var request = Assert.Single(Requests.Requests);
        Assert.Equal((TwoFactorDisableState.Cancelled, TwoFactorDisableRequest.Reasons.AccountChanged), (request.State, request.CancelReason));
    }

    [Fact]
    public async Task The_executor_cancels_a_request_of_an_account_that_can_no_longer_have_one()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync();
        typeof(_Identity).GetProperty(nameof(_Identity.EmailConfirmedAt))!.SetValue(_user, null);
        _time.Advance(pending.DeadlineAt - Now + TimeSpan.FromMinutes(1));
        await Executor().RunAsync(default);
        Assert.Equal(TwoFactorDisableState.Cancelled, Requests.Requests.Single().State);
        Assert.True(_user.IsTwoFactorEnabled);
    }

    // ----- W3 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task At_the_deadline_two_step_verification_is_off_and_everything_is_closed_once()
    {
        await TrustThisBrowserAsync();
        var pending = await StartAsync();
        _time.Advance(TimeSpan.FromHours(48)); // the final reminder goes out
        await Executor().RunAsync(default);
        _time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        await Executor().RunAsync(default);
        Assert.True(_user.IsTwoFactorEnabled, "not before the deadline");

        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, await Executor().RunAsync(default) > 0 ? 1 : 0);
        Assert.False(_user.IsTwoFactorEnabled);
        Assert.Empty(_user.RecoveryCodes.Where(c => c.UsedAt == null));
        Assert.Empty(_kit.Browsers.TrustRows);
        Assert.All(_kit.SessionsRepository.Sessions.Where(s => s.UserId == _user.Id), s => Assert.NotNull(s.RevokedAt));
        Assert.Equal(TwoFactorDisableState.Executed, Requests.Requests.Single(r => r.Id == pending.Id).State);
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableExecuted));
        Assert.Contains(_kit.Publisher.Published, m => m is UserAccessChanged c && c.UserId == _user.Id);

        // A second pass has nothing left to do.
        await Executor().RunAsync(default);
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableExecuted));
    }

    // ----- N1, N2 --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true, "", "https://fr-tech.pl/not-me", true)]
    [InlineData(true, "https://fr-tech.pl/disable-two-factor", " ", true)]
    [InlineData(true, "https://fr-tech.pl/disable-two-factor", "https://fr-tech.pl/not-me", false)]
    [InlineData(false, "", "", false)]
    public void With_the_flag_on_both_pages_must_be_set_and_with_it_off_the_service_still_starts(
        bool enabled, string disableUrl, string notMeUrl, bool fails)
    {
        var validator = new TwoFactorDisableLinksValidator(Options.Create(new TwoFactorDisableConfiguration { Enabled = enabled }));
        var links = new AccountLinksConfiguration { DisableTwoFactorUrl = disableUrl, NotMeUrl = notMeUrl };
        Assert.Equal(fails, validator.Validate(null, links).Failed);
    }

    [Fact]
    public async Task A_deadline_that_passed_without_reminders_sends_them_first_and_executes_24_hours_later()
    {
        await TrustThisBrowserAsync();
        var pending = await StartAsync();
        _time.Advance(pending.DeadlineAt - Now + TimeSpan.FromDays(2)); // the service was down: no reminder went out

        await Executor().RunAsync(default);
        Assert.True(_user.IsTwoFactorEnabled, "not executed without reminders");
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableReminderHalf));
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableReminderFinal));
        Assert.Empty(Notices(AccountNoticeKind.TwoFactorDisableExecuted));

        _time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        await Executor().RunAsync(default);
        Assert.True(_user.IsTwoFactorEnabled, "the reminder must be a full day old");
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableReminderFinal));

        _time.Advance(TimeSpan.FromSeconds(2));
        await Executor().RunAsync(default);
        Assert.False(_user.IsTwoFactorEnabled);
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableExecuted));
    }

    [Fact]
    public async Task A_failing_account_does_not_stop_the_next_ones()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync(password: null);
        var other = _users.AddUser("other@example.com");
        Requests.Add(new TwoFactorDisableRequest(other.Id, TwoFactorDisableMode.Untrusted, TimeSpan.FromDays(14), Now));
        _time.Advance(pending.DeadlineAt - Now + TimeSpan.FromSeconds(1));

        var touched = await Executor(new FailsOnceUnitOfWork(_kit.UnitOfWork)).RunAsync(default);

        Assert.Equal(1, touched); // the first account failed, the second one (not eligible any more) was cancelled
        Assert.Equal(TwoFactorDisableState.Cancelled, Requests.Requests.Single(r => r.UserId == other.Id).State);
        Assert.True(Requests.Requests.Single(r => r.Id == pending.Id).IsPending, "the failed one is tried again on the next pass");
    }

    [Fact]
    public async Task Each_reminder_is_sent_exactly_once_at_half_and_a_day_before_the_end()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync(password: null); // 14 days
        _time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        await Executor().RunAsync(default);
        Assert.Empty(Notices(AccountNoticeKind.TwoFactorDisableReminderHalf));

        _time.Advance(TimeSpan.FromSeconds(2));
        await Executor().RunAsync(default);
        await Executor().RunAsync(default);
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableReminderHalf));
        Assert.Empty(Notices(AccountNoticeKind.TwoFactorDisableReminderFinal));

        _time.Advance(pending.DeadlineAt - TimeSpan.FromHours(24) - Now + TimeSpan.FromSeconds(1));
        await Executor().RunAsync(default);
        await Executor().RunAsync(default);
        var final = Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableReminderFinal));
        Assert.Equal(pending.DeadlineAt, final.Date);
        Assert.Equal(3, Requests.Links.Count(l => l.Kind == TwoFactorDisableLinkKind.NotMe)); // every mail has its own link
        Assert.True(_user.IsTwoFactorEnabled);
    }

    [Fact]
    public async Task The_banner_state_is_visible_in_every_session_and_gone_after_a_cancel()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync();
        var status = await new GetTwoFactorDisableHandler(Requests).HandleAsync(new GetTwoFactorDisable(_user.Id), default);
        Assert.Equal(pending, status.Pending);
        await new CancelTwoFactorDisableHandler(Requests, _kit.Accounts, _kit.UnitOfWork, _time).HandleAsync(new CancelTwoFactorDisable(_user.Id), default);
        Assert.Null((await new GetTwoFactorDisableHandler(Requests).HandleAsync(new GetTwoFactorDisable(_user.Id), default)).Pending);
    }

    // ----- Issuing links -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task No_not_me_link_is_issued_for_a_request_that_was_cancelled()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        var mail = Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableStarted));
        await new CancelTwoFactorDisableHandler(Requests, _kit.Accounts, _kit.UnitOfWork, _time).HandleAsync(new CancelTwoFactorDisable(_user.Id), default);
        Assert.Null(await Issuer().HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default));
    }

    [Fact]
    public async Task A_mailbox_link_is_not_issued_long_after_the_request_for_it()
    {
        await EnableTwoFactorAsync();
        Assert.True(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
        var id = Requests.Links.Single().Id;
        _time.Advance(TimeSpan.FromMinutes(31));
        Assert.Null(await Issuer().HandleAsync(new IssueTwoFactorDisableLink(id), default));
    }

    // ----- Z4 ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(71, 14 * 24, false)]
    [InlineData(72, 14 * 24, true)]
    [InlineData(72, 7 * 24 - 1, false)]
    [InlineData(72, 7 * 24, true)]
    [InlineData(100, 80, false)]
    public void The_service_does_not_start_with_delays_below_the_floors(int trustedHours, int untrustedHours, bool valid)
    {
        var c = new TwoFactorDisableConfiguration { TrustedDelay = TimeSpan.FromHours(trustedHours), UntrustedDelay = TimeSpan.FromHours(untrustedHours) };
        Assert.Equal(valid, TwoFactorDisableConfiguration.Validate(c));
    }

    [Fact]
    public void The_defaults_are_valid_and_the_feature_is_off()
    {
        var c = new TwoFactorDisableConfiguration();
        Assert.True(TwoFactorDisableConfiguration.Validate(c));
        Assert.False(c.Enabled);
        Assert.Equal((TimeSpan.FromHours(72), TimeSpan.FromDays(14)), (c.TrustedDelay, c.UntrustedDelay));
    }

    // ----- "To nie ja" (N3, N4, P4) ---------------------------------------------------------------------------------------

    private ConfirmTwoFactorDisableNotMeHandler NotMe() =>
        new(Requests, _kit.Accounts, _kit.SessionsRepository, _kit.Passwords, _kit.Publisher, _kit.UnitOfWork, _time,
            NullLogger<ConfirmTwoFactorDisableNotMeHandler>.Instance);

    private ValidateTwoFactorDisableNotMeHandler Check() => new(Requests, _time);

    /// <summary>The secret of the "To nie ja" link of a mail, asked from Identity the way Mailer does when it sends.</summary>
    private async Task<string> NotMeTokenAsync(AccountNoticeKind kind = AccountNoticeKind.TwoFactorDisableStarted)
    {
        var mail = Notices(kind).Last();
        var delivery = await Issuer().HandleAsync(new IssueTwoFactorDisableLink(mail.Id), default);
        Assert.StartsWith("https://fr-tech.pl/not-me#token=", delivery!.Url);
        return delivery.Url[(delivery.Url.IndexOf('=') + 1)..];
    }

    [Fact]
    public async Task Opening_the_not_me_link_changes_nothing_however_often()
    {
        await TrustThisBrowserAsync();
        await StartAsync();
        var token = await NotMeTokenAsync();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(Now + TimeSpan.FromDays(7), (await Check().HandleAsync(new ValidateTwoFactorDisableNotMe(token), default)).ExpiresAt);
        }

        Assert.True(Requests.Requests.Single().IsPending);
        Assert.Null(Requests.Links.Single(l => l.Kind == TwoFactorDisableLinkKind.NotMe).UsedAt);
        Assert.NotEmpty(_kit.Browsers.TrustRows);
        Assert.Contains(_kit.SessionsRepository.Sessions, s => s.RevokedAt is null);
        Assert.True(_user.HasPassword);
    }

    [Fact]
    public async Task The_click_cancels_and_secures_the_account()
    {
        await TrustThisBrowserAsync();
        await StartAsync();
        var token = await NotMeTokenAsync();
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(token), default);

        var request = Requests.Requests.Single();
        Assert.Equal((TwoFactorDisableState.Cancelled, TwoFactorDisableRequest.Reasons.NotMe), (request.State, request.CancelReason));
        Assert.Empty(_kit.Browsers.TrustRows);
        Assert.All(_kit.SessionsRepository.Sessions.Where(s => s.UserId == _user.Id), s => Assert.NotNull(s.RevokedAt));
        Assert.False(_user.HasPassword); // forced new password: the old one no longer works
        Assert.NotEqual("hashed:password", _user.Password);
        Assert.Contains(_kit.Publisher.Published, m => m is global::Identity.Application.Messages.SendAccountEmail
            { Kind: global::Identity.Application.Messages.AccountEmailKind.SetPassword });
        Assert.Contains(_kit.Publisher.Published, m => m is UserAccessChanged c && c.UserId == _user.Id);
        Assert.True(_user.IsTwoFactorEnabled); // the intruder's request is gone, two-step verification stays
    }

    [Fact]
    public async Task A_second_use_of_the_link_is_refused()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        var token = await NotMeTokenAsync();
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(token), default);
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(token), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Check().HandleAsync(new ValidateTwoFactorDisableNotMe(token), default));
    }

    [Fact]
    public async Task The_link_works_through_day_7_and_not_on_day_8()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        var token = await NotMeTokenAsync();
        _time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        await Check().HandleAsync(new ValidateTwoFactorDisableNotMe(token), default);
        _time.Advance(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Check().HandleAsync(new ValidateTwoFactorDisableNotMe(token), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(token), default));
        Assert.True(Requests.Requests.Single().IsPending);
    }

    [Fact]
    public async Task The_link_still_works_after_a_password_change()
    {
        await EnableTwoFactorAsync();
        await StartAsync();
        var token = await NotMeTokenAsync();
        var stamp = _user.AccessStamp;
        _user.SetPassword("hashed:new-password", Now); // renews the access stamp
        Assert.NotEqual(stamp, _user.AccessStamp);
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(token), default);
        Assert.Equal(TwoFactorDisableState.Cancelled, Requests.Requests.Single().State);
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(8, true)]
    public async Task Google_connected_within_7_days_is_disconnected_and_an_older_one_stays(int daysAgo, bool stays)
    {
        await EnableTwoFactorAsync();
        _user.LinkGoogle("google-1", "anna@gmail.com", Now.AddDays(-daysAgo));
        await StartAsync();
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(await NotMeTokenAsync()), default);
        Assert.Equal(stays, _user.GoogleSubject is not null);
    }

    [Fact]
    public async Task Google_of_unknown_age_stays()
    {
        await EnableTwoFactorAsync();
        _user.LinkGoogle("google-1", "anna@gmail.com"); // linked before the time was recorded
        await StartAsync();
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(await NotMeTokenAsync()), default);
        Assert.NotNull(_user.GoogleSubject);
    }

    [Fact]
    public async Task Every_mail_has_its_own_link_and_using_one_leaves_the_others()
    {
        await EnableTwoFactorAsync();
        var pending = await StartAsync(password: null);
        var started = await NotMeTokenAsync();
        _time.Advance(TimeSpan.FromDays(7));
        await Executor().RunAsync(default);
        var half = await NotMeTokenAsync(AccountNoticeKind.TwoFactorDisableReminderHalf);
        Assert.NotEqual(started, half);
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(half), default);
        Assert.Equal(TwoFactorDisableState.Cancelled, Requests.Requests.Single(r => r.Id == pending.Id).State);
        // The link of the first mail is still unused, valid and, being a link of its own, not consumed by the other one.
        Assert.Null(Requests.Links.Single(l => l.Id == Notices(AccountNoticeKind.TwoFactorDisableStarted).Single().Id).UsedAt);
    }

    [Fact]
    public async Task A_mailbox_link_is_not_a_not_me_link_and_garbage_is_refused()
    {
        await EnableTwoFactorAsync();
        var proof = await ProofTokenAsync();
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(proof), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe("nonsense"), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
            NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(TwoFactorDisableSecrets.NewToken()), default));
    }

    // ----- the outcome of a used link, cancel by link, the "To nie ja" of the other mails (a8c, a8d, d2, d3) ----------------

    private CancelTwoFactorDisableByLinkHandler Canceller() => new(Requests, _kit.Accounts, _kit.Publisher, _kit.UnitOfWork, _time);

    [Fact]
    public async Task A_used_link_reports_its_request_and_the_start_returns_the_masked_address()
    {
        await TrustThisBrowserAsync();
        var token = await ProofTokenAsync();
        var status = await Starter().HandleAsync(new StartTwoFactorDisable(token, "password"), default);
        Assert.False(string.IsNullOrEmpty(status.MaskedEmail));
        Assert.DoesNotContain(_user.Email, status.MaskedEmail);

        var check = await Checker().HandleAsync(new ValidateTwoFactorDisable(token), default);
        Assert.Equal(TwoFactorDisableCheckDto.PendingState, check.State);
        Assert.Equal(status.Pending!.Id, check.Pending!.Id);
        Assert.Equal(status.MaskedEmail, check.MaskedEmail);
    }

    [Fact]
    public async Task Cancelling_by_the_link_cancels_once_and_sends_the_cancel_mail_with_a_not_me_link()
    {
        await TrustThisBrowserAsync();
        var token = await ProofTokenAsync();
        var pending = (await Starter().HandleAsync(new StartTwoFactorDisable(token, "password"), default)).Pending!;

        var outcome = await Canceller().HandleAsync(new CancelTwoFactorDisableByLink(token), default);
        Assert.Equal(TwoFactorDisableCheckDto.Cancelled, outcome.State);
        Assert.Equal((TwoFactorDisableState.Cancelled, TwoFactorDisableRequest.Reasons.User),
            (Requests.Requests.Single(r => r.Id == pending.Id).State, Requests.Requests.Single(r => r.Id == pending.Id).CancelReason));
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableCancelled));
        Assert.True(_user.IsTwoFactorEnabled);

        // Again: nothing new is sent, the answer stays.
        Assert.Equal(TwoFactorDisableCheckDto.Cancelled, (await Canceller().HandleAsync(new CancelTwoFactorDisableByLink(token), default)).State);
        Assert.Single(Notices(AccountNoticeKind.TwoFactorDisableCancelled));
        Assert.Equal(TwoFactorDisableCheckDto.Cancelled, (await Checker().HandleAsync(new ValidateTwoFactorDisable(token), default)).State);

        // The "To nie ja" of that mail leads to the not-me page and works.
        var notMe = await NotMeTokenAsync(AccountNoticeKind.TwoFactorDisableCancelled);
        Assert.NotEmpty(notMe);
        await NotMe().HandleAsync(new ConfirmTwoFactorDisableNotMe(notMe), default);
    }

    [Fact]
    public async Task Cancelling_by_a_link_that_was_never_used_or_is_garbage_is_refused()
    {
        await EnableTwoFactorAsync();
        Assert.True(await Mails().SendAsync(new SendTwoFactorDisableLink(Guid.NewGuid(), _user.Email), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Canceller().HandleAsync(new CancelTwoFactorDisableByLink("nope"), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
            Canceller().HandleAsync(new CancelTwoFactorDisableByLink(TwoFactorDisableSecrets.NewToken()), default));
    }

    [Fact]
    public async Task The_old_link_shows_the_disabled_outcome_after_the_deadline()
    {
        await TrustThisBrowserAsync();
        var token = await ProofTokenAsync();
        await Starter().HandleAsync(new StartTwoFactorDisable(token, "password"), default);
        _time.Advance(TimeSpan.FromHours(48));
        await Executor().RunAsync(default);
        _time.Advance(TimeSpan.FromHours(25));
        await Executor().RunAsync(default);
        Assert.False(_user.IsTwoFactorEnabled);

        var check = await Checker().HandleAsync(new ValidateTwoFactorDisable(token), default);
        Assert.Equal(TwoFactorDisableCheckDto.Disabled, check.State);
        Assert.False(string.IsNullOrEmpty(check.MaskedEmail));
        // And the executed mail has a not-me link of its own.
        Assert.Contains("/not-me#token=", (await Issuer().HandleAsync(new IssueTwoFactorDisableLink(Notices(AccountNoticeKind.TwoFactorDisableExecuted).Last().Id), default))!.Url);
    }
}
