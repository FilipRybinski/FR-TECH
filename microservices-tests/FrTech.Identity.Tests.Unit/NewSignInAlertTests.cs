using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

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
        Assert.Equal(_user.Id, alert.UserId);
        // The transport message id is the alert id, so a redelivered copy is recognisable (no hard-coded kind in the publisher).
        Assert.Equal(alert.Id, _kit.Publisher.MessageIds[alert]);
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
        await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(unconfirmed.Email));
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

        await _kit.Sessions.StartAsync(unconfirmed, false, SessionMethod.Password, TwoFactorDecision.On(unconfirmed.TwoFactorEnabledAt), firstSignIn: false, secondStepVerified: false, default);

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

    private static AccountLinksConfiguration Links(string? sessions = null, string? forgot = null, string? reset = null, string origin = "https://fr-tech.pl") => new()
    {
        ResetPasswordUrl = reset ?? "https://fr-tech.pl/reset-password",
        CompleteSignUpUrl = $"{origin}/complete-sign-up",
        SignInUrl = $"{origin}/login",
        SessionsUrl = sessions ?? "https://fr-tech.pl/app/settings/security",
        ForgotPasswordUrl = forgot ?? "https://fr-tech.pl/forgot-password",
    };

    private static bool Invalid(AccountLinksConfiguration links, string environment = "Development") =>
        new AccountLinksValidator(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = environment }).Validate(null, links).Failed;

    [Theory]
    [InlineData("", true)]
    [InlineData("/app/settings/security", true)]
    [InlineData("http://example.com/app/settings/security", true)]
    [InlineData("https://name:password@fr-tech.pl/app/settings/security", true)]
    [InlineData("https://fr-tech.pl/app/settings/security", false)]
    [InlineData("https://fr-tech.pl/app/settings/security/", true)]
    [InlineData("https://fr-tech.pl/app/settings/security?next=https://evil.example", true)]
    [InlineData("https://fr-tech.pl/app/settings/security#x", true)]
    [InlineData("https://fr-tech.pl/app/settings", true)]
    [InlineData("https://fr-tech.pl/login", true)]
    [InlineData("https://evil.example/app/settings/security", true)]
    [InlineData("https://fr-tech.pl.evil.example/app/settings/security", true)]
    [InlineData("https://fr-tech.pl:8443/app/settings/security", true)]
    public void The_sessions_link_is_the_security_page_on_the_address_of_the_app(string url, bool invalid) =>
        Assert.Equal(invalid, Invalid(Links(sessions: url)));

    [Theory]
    [InlineData("", true)]
    [InlineData("https://fr-tech.pl/forgot-password", false)]
    [InlineData("https://fr-tech.pl/reset-password", true)]
    [InlineData("https://fr-tech.pl/forgot-password?x=1", true)]
    [InlineData("https://evil.example/forgot-password", true)]
    [InlineData("http://fr-tech.pl/forgot-password", true)]
    [InlineData("https://user@fr-tech.pl/forgot-password", true)]
    public void The_reset_link_is_the_forgot_password_page_on_the_address_of_the_app(string url, bool invalid) =>
        Assert.Equal(invalid, Invalid(Links(forgot: url)));

    [Fact]
    public void Plain_http_is_accepted_only_on_a_loopback_app_and_both_links_must_follow_it()
    {
        var local = Links("http://localhost:4200/app/settings/security", "http://localhost:4200/forgot-password",
            "http://localhost:4200/reset-password", "http://localhost:4200");
        Assert.False(Invalid(local));
        Assert.True(Invalid(local, "Production"));
        Assert.False(Invalid(Links("http://127.0.0.1:8080/app/settings/security", "http://127.0.0.1:8080/forgot-password",
            "http://127.0.0.1:8080/reset-password", "http://127.0.0.1:8080")));
        // A local reset link does not make a public sessions link acceptable, and the other way round.
        Assert.True(Invalid(Links("https://fr-tech.pl/app/settings/security", "http://localhost:4200/forgot-password",
            "http://localhost:4200/reset-password")));
        Assert.True(Invalid(Links(reset: "http://example.com/reset-password")));
        Assert.True(Invalid(Links(reset: "")));
    }

    [Fact]
    public void The_shipped_settings_pass_the_check()
    {
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, file);
            var section = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)).RootElement
                .GetProperty(nameof(AccountLinksConfiguration));
            var links = new AccountLinksConfiguration
            {
                ResetPasswordUrl = section.GetProperty(nameof(AccountLinksConfiguration.ResetPasswordUrl)).GetString()!,
                SessionsUrl = section.GetProperty(nameof(AccountLinksConfiguration.SessionsUrl)).GetString()!,
                ForgotPasswordUrl = section.GetProperty(nameof(AccountLinksConfiguration.ForgotPasswordUrl)).GetString()!,
                CompleteSignUpUrl = section.GetProperty(nameof(AccountLinksConfiguration.CompleteSignUpUrl)).GetString()!,
                SignInUrl = section.GetProperty(nameof(AccountLinksConfiguration.SignInUrl)).GetString()!,
            };
            Assert.False(Invalid(links), file);
        }
    }

    // ---- limit of alerts per account (D-A3) ----

    private async Task SignInFromFreshBrowserAsync(string? email = null, string? ip = null)
    {
        _kit.Cookies.BrowserId = null;
        _kit.Client.IpAddress = ip ?? "83.24.10.7";
        await SignInAsync(email ?? _user.Email);
    }

    [Fact]
    public async Task The_first_alert_of_an_account_is_always_sent()
    {
        await SignInFromFreshBrowserAsync();

        Assert.Single(Alerts);
        Assert.Equal((Now, 1), _kit.SessionsRepository.AlertLimits[_user.Id]);
    }

    [Fact]
    public async Task An_account_gets_at_most_three_alerts_an_hour_whatever_the_browser_cookie_or_address()
    {
        for (var i = 0; i < 6; i++)
        {
            // Every sign-in comes with a brand-new cookie and another address: neither is what the limit counts.
            await SignInFromFreshBrowserAsync(ip: $"83.24.10.{i + 1}");
            _clock.Advance(TimeSpan.FromMinutes(5));
        }

        Assert.Equal(3, Alerts.Count());
        Assert.Equal(6, _kit.SessionsRepository.Sessions.Count);
        Assert.Equal(3, _kit.SessionsRepository.AlertLimits[_user.Id].SentCount);
    }

    [Fact]
    public async Task A_sign_in_over_the_limit_succeeds_but_its_browser_stays_unknown_and_alerts_once_the_window_has_passed()
    {
        for (var i = 0; i < 3; i++)
        {
            await SignInFromFreshBrowserAsync();
        }

        await SignInFromFreshBrowserAsync();
        var suppressedBrowser = _kit.Cookies.BrowserId!;

        Assert.Equal(3, Alerts.Count());
        Assert.Equal(4, _kit.SessionsRepository.Sessions.Count);
        Assert.NotNull(_kit.Cookies.RefreshToken);
        Assert.DoesNotContain(_kit.Browsers.Rows.Keys, key => key.Hash == BrowserId.Hash(suppressedBrowser));

        // The same browser, after the window: it is still new for the account, so it alerts.
        _clock.Advance(SignInAlertLimit.Window + TimeSpan.FromSeconds(1));
        await SignInAsync(_user.Email);

        Assert.Equal(4, Alerts.Count());
        Assert.Contains(_kit.Browsers.Rows.Keys, key => key.Hash == BrowserId.Hash(suppressedBrowser));
        Assert.Equal((Now, 1), _kit.SessionsRepository.AlertLimits[_user.Id]);
    }

    [Fact]
    public async Task The_limit_is_per_account_and_a_failed_save_does_not_use_a_slot()
    {
        var other = AddUser("bartek@example.com");
        for (var i = 0; i < 3; i++)
        {
            await SignInFromFreshBrowserAsync();
        }

        await SignInFromFreshBrowserAsync(other.Email);
        Assert.Equal(4, Alerts.Count());
        Assert.Equal(1, Alerts.Count(alert => alert.Email == other.Email));

        _kit.SessionsRepository.FailWith = new InvalidOperationException("Failed to save the session.");
        await Assert.ThrowsAsync<InvalidOperationException>(() => SignInFromFreshBrowserAsync(other.Email));
        _kit.SessionsRepository.FailWith = null;
        Assert.Equal(1, _kit.SessionsRepository.AlertLimits[other.Id].SentCount);
    }

    // ---- the very first sign-in of an account is silent (D-A2, user decision R1) ----

    [Fact]
    public async Task The_first_sign_in_of_an_account_remembers_its_browser_without_an_alert_or_a_slot_of_the_limit()
    {
        var fresh = AddUser("nowa@example.com", signedInBefore: false);

        await SignInAsync(fresh.Email);

        Assert.Single(_kit.SessionsRepository.Sessions);
        Assert.NotNull(_kit.Cookies.RefreshToken);
        Assert.Empty(Alerts);
        Assert.Empty(_kit.Publisher.Pending);
        var row = Assert.Single(_kit.Browsers.Rows);
        Assert.Equal((fresh.Id, BrowserId.Hash(_kit.Cookies.BrowserId!)), row.Key);
        Assert.False(_kit.SessionsRepository.AlertLimits.ContainsKey(fresh.Id));
        Assert.Equal(Now, _users.LastSignIn[fresh.Id]);
    }

    [Fact]
    public async Task The_same_browser_never_alerts_afterwards_and_a_second_new_browser_alerts()
    {
        var fresh = AddUser("nowa@example.com", signedInBefore: false);
        await SignInAsync(fresh.Email);
        var first = _kit.Cookies.BrowserId;
        await _kit.Sessions.EndAsync(default);

        await SignInAsync(fresh.Email);
        Assert.Equal(first, _kit.Cookies.BrowserId);
        Assert.Empty(Alerts);

        await SignInFromFreshBrowserAsync(fresh.Email);
        var alert = Assert.Single(Alerts);
        Assert.Equal(fresh.Email, alert.Email);
        Assert.Equal(AccountNoticeKind.NewSignIn, alert.Kind);
        Assert.Equal(2, _kit.Browsers.Rows.Count);
        Assert.Equal(1, _kit.SessionsRepository.AlertLimits[fresh.Id].SentCount);
    }

    [Fact]
    public async Task A_silent_first_sign_in_leaves_the_whole_limit_for_the_alerts_that_follow()
    {
        var fresh = AddUser("nowa@example.com", signedInBefore: false);
        await SignInAsync(fresh.Email);

        for (var i = 0; i < 4; i++)
        {
            await SignInFromFreshBrowserAsync(fresh.Email);
        }

        Assert.Equal(SignInAlertLimit.MaxAlerts, Alerts.Count());
        Assert.Equal(SignInAlertLimit.MaxAlerts, _kit.SessionsRepository.AlertLimits[fresh.Id].SentCount);
    }

    [Fact]
    public async Task An_account_whose_browsers_were_forgotten_is_not_first_again_and_alerts()
    {
        var fresh = AddUser("nowa@example.com", signedInBefore: false);
        await SignInAsync(fresh.Email);
        Assert.Empty(Alerts);

        // Password reset and "sign out everywhere" forget every browser of the account (D-A2).
        _kit.Browsers.Forget(fresh.Id, keepHash: null);
        await SignInAsync(fresh.Email);

        Assert.Equal(AccountNoticeKind.NewSignIn, Assert.Single(Alerts).Kind);
        Assert.Single(_kit.Browsers.Rows);
    }

    [Fact]
    public async Task A_first_sign_in_of_another_account_does_not_change_the_rules_of_this_one()
    {
        var fresh = AddUser("nowa@example.com", signedInBefore: false);
        await SignInAsync(fresh.Email);

        // The account that signed in before gets the alert on the very same browser.
        await SignInAsync(_user.Email);

        Assert.Equal(_user.Email, Assert.Single(Alerts).Email);
    }

    // ---- ending sessions forgets the browsers (Opus R2, D-A2) ----

    [Fact]
    public async Task Ending_the_other_sessions_forgets_every_browser_except_this_one()
    {
        await SignInFromFreshBrowserAsync();
        var intruder = _kit.Cookies.BrowserId!;
        await SignInFromFreshBrowserAsync();
        var mine = _kit.Cookies.BrowserId!;
        Assert.Equal(2, _kit.Browsers.Rows.Count);

        await new RevokeOtherSessionsHandler(_kit.Actions)
            .HandleAsync(new RevokeOtherSessions(_user.Id), default);

        Assert.Equal(BrowserId.Hash(mine), Assert.Single(_kit.Browsers.Rows).Key.Hash);
        // The intruder's browser alerts again; this browser does not.
        _kit.Cookies.BrowserId = intruder;
        var before = Alerts.Count();
        await SignInAsync(_user.Email);
        Assert.Equal(before + 1, Alerts.Count());
        _kit.Cookies.BrowserId = mine;
        await SignInAsync(_user.Email);
        Assert.Equal(before + 1, Alerts.Count());
    }

    private _Identity AddUser(string email, bool confirmed = true, bool signedInBefore = true)
    {
        var user = _users.AddUser(email, confirmed, signedInBefore);
        typeof(_Identity).GetProperty(nameof(_Identity.Role))?.SetValue(user, new Role("User"));
        return user;
    }

    private Task<SignInOutcome> SignInAsync(string email, string password = "password") =>
        _kit.SignIn.HandleAsync(new SignIn(email, password), default);
}
