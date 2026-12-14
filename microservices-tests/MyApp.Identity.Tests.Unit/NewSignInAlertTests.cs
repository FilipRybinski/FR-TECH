using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Identity.Tests.Unit;

public sealed class NewSignInAlertTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;

    public NewSignInAlertTests()
    {
        _kit = new SessionKit(_users, _clock);
        _kit.Publisher.Transactional = true;
        _user = AddUser("anna@example.com");
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;
    private IEnumerable<AccountNoticeEmail> Alerts => _kit.Publisher.Published.OfType<AccountNoticeEmail>();

    [Fact]
    public async Task A_new_browser_gets_one_alert_even_with_notification_emails_disabled()
    {
        _user.SetPreferences(new UserPreferences(_user.Id, UserPreferences.DefaultTheme, UserPreferences.DefaultLanguage,
            emailNotifications: false, Now));

        await SignInAsync(_user.Email);

        var session = Assert.Single(_kit.SessionsRepository.Sessions);
        var alert = Assert.Single(Alerts);
        Assert.Equal(AccountNoticeKind.NewSignIn, alert.Kind);
        Assert.Equal(_user.Email, alert.Email);
        Assert.Equal(session.CreatedAt, alert.Date);
        Assert.Equal(_kit.Links.SessionsUrl, alert.ActionUrl);
        Assert.Equal(_kit.Links.ForgotPasswordUrl, alert.SecurityUrl);
        Assert.Equal((session.Browser, session.Os), (alert.Browser, alert.Os));
        Assert.NotEqual(session.Id, alert.Id);
        Assert.Null(alert.Detail);
        Assert.Null(alert.ValidFor);
        Assert.NotNull(_kit.Cookies.BrowserId);
        Assert.Equal(Now.AddDays(400), _kit.Cookies.BrowserIdExpiresAt);
        var row = Assert.Single(_kit.Browsers.Rows);
        Assert.Equal((_user.Id, BrowserId.Hash(_kit.Cookies.BrowserId)), row.Key);
        Assert.Equal((Now, Now), row.Value);
    }

    [Fact]
    public async Task A_known_browser_keeps_its_cookie_and_updates_last_seen_without_another_alert()
    {
        await SignInAsync(_user.Email);
        var firstSeen = Now;
        var browserId = _kit.Cookies.BrowserId;
        var family = Assert.Single(_kit.SessionsRepository.Sessions).Id;
        await _kit.Sessions.EndAsync(default);
        _clock.Advance(TimeSpan.FromDays(2));

        await SignInAsync(_user.Email);

        Assert.Single(Alerts);
        Assert.Equal(browserId, _kit.Cookies.BrowserId);
        Assert.Equal(2, _kit.Cookies.BrowserIdSets);
        Assert.Equal(Now.AddDays(400), _kit.Cookies.BrowserIdExpiresAt);
        Assert.Equal((firstSeen, Now), Assert.Single(_kit.Browsers.Rows).Value);
        Assert.NotEqual(family, _kit.SessionsRepository.Sessions.Last().Id);
    }

    [Fact]
    public async Task A_cookie_known_to_another_account_is_new_for_this_account()
    {
        var other = AddUser("bartek@example.com");
        await SignInAsync(other.Email);
        var sharedCookie = _kit.Cookies.BrowserId;

        await SignInAsync(_user.Email);

        Assert.Equal(new[] { other.Email, _user.Email }, Alerts.Select(alert => alert.Email));
        Assert.Equal(sharedCookie, _kit.Cookies.BrowserId);
        Assert.Equal(2, _kit.Browsers.Rows.Count);
    }

    [Fact]
    public async Task Failed_sign_in_neither_queues_an_alert_nor_registers_a_browser()
    {
        var unconfirmed = AddUser("unconfirmed@example.com", confirmed: false);
        var blocked = AddUser("blocked@example.com");
        blocked.Block(null, null, false, Guid.NewGuid(), Now);

        await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(_user.Email, FakePasswordManager.WrongPassword));
        await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync("unknown@example.com"));
        await Assert.ThrowsAsync<EmailNotConfirmedException>(() => SignInAsync(unconfirmed.Email));
        await Assert.ThrowsAsync<AccountBlockedException>(() => SignInAsync(blocked.Email));
        Assert.Empty(Alerts);
        Assert.Empty(_kit.Browsers.Rows);
        Assert.Empty(_kit.SessionsRepository.Sessions);
        Assert.Null(_kit.Cookies.BrowserId);
    }

    [Fact]
    public async Task A_session_started_for_an_unconfirmed_account_never_sends_an_alert()
    {
        var unconfirmed = AddUser("unconfirmed@example.com", confirmed: false);

        await _kit.Sessions.StartAsync(unconfirmed, false, SessionMethod.Password, default);

        Assert.Single(_kit.SessionsRepository.Sessions);
        Assert.Single(_kit.Browsers.Rows);
        Assert.Empty(Alerts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public async Task A_malformed_cookie_is_replaced_and_counts_as_a_new_browser(string invalid)
    {
        _kit.Cookies.BrowserId = invalid;

        await SignInAsync(_user.Email);

        var browserId = Assert.IsType<string>(_kit.Cookies.BrowserId);
        Assert.NotEqual(invalid, browserId);
        Assert.Equal(browserId, BrowserId.Validate(browserId));
        Assert.Equal(BrowserId.Hash(browserId), Assert.Single(_kit.Browsers.Rows).Key.Hash);
        Assert.Single(Alerts);
    }

    [Fact]
    public async Task A_failed_session_save_rolls_back_the_alert_and_leaves_the_cookies_untouched()
    {
        _kit.SessionsRepository.FailWith = new InvalidOperationException("Failed to save the session.");

        await Assert.ThrowsAsync<InvalidOperationException>(() => SignInAsync(_user.Email));

        Assert.Empty(_kit.Browsers.Rows);
        Assert.Empty(Alerts);
        Assert.Empty(_kit.Publisher.Pending);
        Assert.Empty(_kit.SessionsRepository.Sessions);
        Assert.Empty(_kit.RefreshTokens.Tokens);
        Assert.Null(_kit.Cookies.BrowserId);
        Assert.Null(_kit.Cookies.RefreshToken);

        _kit.SessionsRepository.FailWith = null;
        await SignInAsync(_user.Email);
        Assert.Single(Alerts);
        Assert.Single(_kit.Browsers.Rows);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("/app/settings/security", true)]
    [InlineData("http://example.com/app/settings/security", true)]
    [InlineData("https://name:password@example.com/app/settings/security", true)]
    [InlineData("https://example.com/app/settings/security", false)]
    [InlineData("http://localhost:8080/app/settings/security", false)]
    [InlineData("http://127.0.0.1:8080/app/settings/security", false)]
    public void The_sessions_link_requires_an_absolute_secure_url_outside_loopback(string url, bool invalid) =>
        Assert.Equal(invalid, new AccountLinksValidator().Validate(null, new AccountLinksConfiguration { SessionsUrl = url }).Failed);

    private _Identity AddUser(string email, bool confirmed = true)
    {
        var user = _users.AddUser(email, confirmed);
        typeof(_Identity).GetProperty(nameof(_Identity.Role))?.SetValue(user, new Role("User"));
        return user;
    }

    private Task<SignInOutcome> SignInAsync(string email, string password = "password") =>
        _kit.SignIn.HandleAsync(new SignIn(email, password), default);
}
