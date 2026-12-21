using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Entities;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// D1: a browser is trusted only after the SECOND step of a sign-in (authenticator or backup code) was passed in it; trust ends
/// 30 days after the last use or 90 days after the grant, and is withdrawn by a password change (also in the current browser),
/// a reset, "To nie ja", switching two-step verification off and "Usuń". Fakes with the rules of the SQL; synthetic data.
/// </summary>
public class BrowserTrustTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;
    private string _secret = string.Empty;
    private IReadOnlyList<string> _recovery = [];

    public BrowserTrustTests()
    {
        _kit = new SessionKit(_users, _time);
        _user = _users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_user, new Role("User"));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private async Task EnableTwoFactorAsync()
    {
        var protector = new FakeSecretProtector();
        var options = Options.Create(_kit.TwoFactorConfiguration);
        var actions = _kit.Actions;
        var setup = await new SetupTwoFactorHandler(actions, protector, options).HandleAsync(new SetupTwoFactor(_user.Id, "password"), default);
        var codes = await new EnableTwoFactorHandler(actions, protector, options)
            .HandleAsync(new EnableTwoFactor(_user.Id, Totp.CodeAt(setup.Secret, Now)), default);
        _secret = setup.Secret;
        _recovery = codes.RecoveryCodes;
        _time.Advance(TimeSpan.FromSeconds(30));
    }

    private SignInTwoFactorHandler Second() => new(_kit.Tickets, _kit.Accounts, new TwoFactorCodes(new FakeSecretProtector(), _time),
        _kit.Throttle, _kit.Flow, _kit.UnitOfWork, _time);

    /// <summary>Password step and second step in this browser (the cookie of the fake is the browser).</summary>
    private async Task SignInWithSecondStepAsync(bool recoveryCode = false)
    {
        var first = await _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default);
        Assert.NotNull(first.Step?.Challenge);
        var done = await Second().HandleAsync(new SignInTwoFactor(first.Step!.Challenge!,
            recoveryCode ? null : Totp.CodeAt(_secret, Now), recoveryCode ? _recovery[0] : null), default);
        Assert.NotNull(done.User);
        _time.Advance(TimeSpan.FromSeconds(30));
    }

    private Task<bool> IsTrustedAsync() =>
        _kit.Browsers.IsTrustedAsync(_user.Id, _kit.Sessions.CurrentBrowserHash()!, Now, default);

    [Fact]
    public async Task The_browser_is_trusted_after_the_authenticator_code()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();
        Assert.True(await IsTrustedAsync());
    }

    [Fact]
    public async Task The_browser_is_trusted_after_a_backup_code()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync(recoveryCode: true);
        Assert.True(await IsTrustedAsync());
    }

    [Fact]
    public async Task A_password_only_sign_in_does_not_trust_the_browser()
    {
        var done = await _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default);
        Assert.NotNull(done.User);
        Assert.Empty(_kit.Browsers.TrustRows);
    }

    [Fact]
    public async Task A_challenge_that_is_not_answered_does_not_trust_the_browser()
    {
        await EnableTwoFactorAsync();
        var first = await _kit.SignIn.HandleAsync(new SignIn(_user.Email, "password"), default);
        Assert.NotNull(first.Step?.Challenge);
        Assert.Empty(_kit.Browsers.TrustRows);
    }

    [Fact]
    public async Task Trust_ends_30_days_after_the_last_use()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();
        _time.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1));
        Assert.True(await IsTrustedAsync());
        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(await IsTrustedAsync());
    }

    [Fact]
    public async Task Trust_ends_90_days_after_the_grant_however_often_it_was_used()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();
        // Used every 25 days: the idle limit never applies, the absolute one does.
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromDays(25));
            Assert.True(await IsTrustedAsync());
            await SignInWithSecondStepAsync();
        }

        // 75 days after the grant plus the three 30-second steps; the next use is on day 100.
        _time.Advance(TimeSpan.FromDays(16));
        Assert.False(await IsTrustedAsync());
    }

    [Fact]
    public async Task A_password_change_withdraws_trust_also_of_the_current_browser()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();
        _kit.Cookies.SignedInUserId = _user.Id;

        await new ChangePasswordHandler(_kit.Actions).HandleAsync(new ChangePassword(_user.Id, "password", "New-password-1!"), default);

        Assert.False(await IsTrustedAsync());
        Assert.True(_kit.Browsers.Rows.ContainsKey((_user.Id, _kit.Sessions.CurrentBrowserHash()!)));
    }

    [Fact]
    public async Task Switching_two_step_verification_off_withdraws_trust()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();

        var codes = new TwoFactorCodes(new FakeSecretProtector(), _time);
        await new DisableTwoFactorHandler(_kit.Actions, codes).HandleAsync(new DisableTwoFactor(_user.Id, "password", Totp.CodeAt(_secret, Now)), default);

        Assert.False(await IsTrustedAsync());
    }

    [Fact]
    public async Task Remove_withdraws_one_browser_and_remove_all_every_one()
    {
        await EnableTwoFactorAsync();
        await SignInWithSecondStepAsync();
        var hash = _kit.Sessions.CurrentBrowserHash()!;
        var remove = new RemoveTrustedBrowserHandler(_kit.Browsers, _kit.Actions, new AlwaysConfirmedProofs());

        await remove.HandleAsync(new RemoveTrustedBrowser(_user.Id, hash), default);
        Assert.False(await IsTrustedAsync());
        await Assert.ThrowsAsync<global::Identity.Core.Exceptions.TrustedBrowserNotFoundException>(() =>
            remove.HandleAsync(new RemoveTrustedBrowser(_user.Id, hash), default));

        await SignInWithSecondStepAsync();
        Assert.True(await IsTrustedAsync());
        await new RemoveAllTrustedBrowsersHandler(_kit.Browsers, _kit.Actions, new AlwaysConfirmedProofs()).HandleAsync(new RemoveAllTrustedBrowsers(_user.Id), default);
        Assert.False(await IsTrustedAsync());
    }
}
