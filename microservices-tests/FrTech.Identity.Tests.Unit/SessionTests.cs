using Identity.Application.Handlers.IsAuthorized;
using Identity.Application.Handlers.Logout;
using Identity.Application.Queries.RefreshSession;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Refresh tokens, "Zapamiętaj mnie" and the sign-in limit (docs/ARCHITECTURE.md § 3.1).</summary>
public class SessionTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly SessionKit _kit;
    private readonly _Identity _user;

    public SessionTests()
    {
        _kit = new SessionKit(_users, _time);
        _user = _users.AddUser();
        typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(_user, new Role("User"));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private RefreshSessionHandler Refresh =>
        new(_kit.Sessions, _users, _time, Options.Create(new AdministrationConfiguration()));

    private Task SignInAsync(bool rememberMe = false, string password = "password") =>
        _kit.SignIn.HandleAsync(new SignIn(_user.Email, password, rememberMe), default);

    // --- sign-in and "Zapamiętaj mnie" ---

    [Fact]
    public async Task Sign_in_without_remember_me_sets_a_browser_session_refresh_cookie_valid_for_a_day()
    {
        await SignInAsync();

        Assert.NotNull(_kit.Cookies.Cookie);
        Assert.NotNull(_kit.Cookies.RefreshToken);
        Assert.Null(_kit.Cookies.RefreshExpiresAt);
        var token = Assert.Single(_kit.RefreshTokens.Tokens);
        Assert.Equal(Now.AddDays(1), token.ExpiresAt);
        Assert.Equal(Now.AddDays(90), token.FamilyExpiresAt);
        Assert.False(token.RememberMe);
        // Only the hash is stored.
        Assert.Equal(RefreshTokenValue.Hash(_kit.Cookies.RefreshToken!), token.TokenHash);
        Assert.NotEqual(_kit.Cookies.RefreshToken, token.TokenHash);
    }

    [Fact]
    public async Task Remember_me_sets_a_persistent_cookie_for_30_days()
    {
        await SignInAsync(rememberMe: true);

        var token = Assert.Single(_kit.RefreshTokens.Tokens);
        Assert.True(token.RememberMe);
        Assert.Equal(Now.AddDays(30), token.ExpiresAt);
        Assert.Equal(Now.AddDays(30), _kit.Cookies.RefreshExpiresAt);
    }

    // --- renewal ---

    [Fact]
    public async Task Refresh_rotates_the_token_and_issues_a_new_jwt()
    {
        await SignInAsync(rememberMe: true);
        var first = _kit.Cookies.RefreshToken;
        _time.Advance(TimeSpan.FromDays(10));

        var result = await Refresh.HandleAsync(new RefreshSession(), default);

        Assert.Equal(_user.Id, result.Id);
        Assert.NotEqual(first, _kit.Cookies.RefreshToken);
        Assert.Equal(2, _kit.Authenticator.Issued.Count);
        var (old, current) = (_kit.RefreshTokens.Tokens[0], _kit.RefreshTokens.Tokens[1]);
        Assert.Equal(Now, old.ReplacedAt);
        Assert.Equal(current.Id, old.ReplacedById);
        Assert.Equal(old.FamilyId, current.FamilyId);
        // Sliding: 30 days from the renewal, the family end stays.
        Assert.Equal(Now.AddDays(30), current.ExpiresAt);
        Assert.Equal(old.FamilyExpiresAt, current.FamilyExpiresAt);
        Assert.Equal(Now, _users.LastSeen[_user.Id]);
        Assert.Single(_kit.Publisher.Published.OfType<AccountNoticeEmail>());
        Assert.Equal(1, _kit.Cookies.BrowserIdSets);
    }

    [Fact]
    public async Task Refresh_cannot_rotate_a_token_under_an_outdated_account_stamp()
    {
        await SignInAsync();
        _user.RequestEmailChange("new@example.com", Now);
        _kit.RefreshTokens.BeforeReplace = () => _user.ConfirmEmailChange(Now);

        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
        Assert.Single(_kit.RefreshTokens.Tokens);
        Assert.Single(_kit.Authenticator.Issued);
        Assert.Null(_kit.Cookies.RefreshToken);
    }

    [Fact]
    public async Task Renewal_never_goes_past_the_absolute_limit()
    {
        await SignInAsync(rememberMe: true);
        var familyEnd = _kit.RefreshTokens.Tokens[0].FamilyExpiresAt;
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromDays(29));
            await Refresh.HandleAsync(new RefreshSession(), default);
        }

        Assert.Equal(familyEnd, _kit.RefreshTokens.Tokens[^1].ExpiresAt);
        _time.Advance(TimeSpan.FromDays(4));   // day 91

        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
        Assert.Null(_kit.Cookies.RefreshToken);
    }

    [Fact]
    public async Task Session_without_remember_me_ends_a_day_after_the_last_renewal()
    {
        await SignInAsync();
        _time.Advance(TimeSpan.FromHours(23));
        await Refresh.HandleAsync(new RefreshSession(), default);
        _time.Advance(TimeSpan.FromHours(23));
        await Refresh.HandleAsync(new RefreshSession(), default);
        Assert.Null(_kit.Cookies.RefreshExpiresAt);

        _time.Advance(TimeSpan.FromHours(25));
        var error = await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));

        Assert.Equal((401, "SESSION_EXPIRED"), (error.StatusCode, error.Code));
        Assert.Null(_kit.Cookies.Cookie);
    }

    [Fact]
    public async Task Refresh_without_a_cookie_is_401()
    {
        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
    }

    [Fact]
    public async Task Refresh_with_an_unknown_token_is_401_and_removes_the_cookies()
    {
        _kit.Cookies.RefreshToken = "made-up";
        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
        Assert.Null(_kit.Cookies.RefreshToken);
    }

    [Fact]
    public async Task A_replaced_token_within_the_grace_period_gets_a_jwt_but_no_new_refresh_token()
    {
        await SignInAsync();
        var first = _kit.Cookies.RefreshToken;
        await Refresh.HandleAsync(new RefreshSession(), default);
        var second = _kit.Cookies.RefreshToken;
        _time.Advance(TimeSpan.FromSeconds(10));

        // A parallel request (another tab) still sent the first token.
        _kit.Cookies.RefreshToken = first;
        var sets = _kit.Cookies.RefreshSets;
        await Refresh.HandleAsync(new RefreshSession(), default);

        Assert.Equal(sets, _kit.Cookies.RefreshSets);
        Assert.Equal(2, _kit.RefreshTokens.Tokens.Count);
        Assert.All(_kit.RefreshTokens.Tokens, t => Assert.False(t.IsRevoked));
        Assert.Equal(3, _kit.Authenticator.Issued.Count);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task A_replaced_token_used_after_the_grace_period_revokes_the_whole_sign_in()
    {
        await SignInAsync();
        var stolen = _kit.Cookies.RefreshToken;
        await Refresh.HandleAsync(new RefreshSession(), default);
        var current = _kit.Cookies.RefreshToken;
        _time.Advance(TimeSpan.FromMinutes(1));

        _kit.Cookies.RefreshToken = stolen;
        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
        Assert.All(_kit.RefreshTokens.Tokens, t => Assert.True(t.IsRevoked));

        // The rightful owner's newer token stops working too.
        _kit.Cookies.RefreshToken = current;
        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
    }

    [Fact]
    public async Task Refresh_of_a_blocked_account_is_403_and_ends_its_sessions()
    {
        await SignInAsync();
        _user.Block(null, null, false, Guid.NewGuid(), Now);

        await Assert.ThrowsAsync<AccountBlockedException>(() => Refresh.HandleAsync(new RefreshSession(), default));
        Assert.All(_kit.RefreshTokens.Tokens, t => Assert.True(t.IsRevoked));
        Assert.Null(_kit.Cookies.RefreshToken);
    }

    [Fact]
    public async Task Refresh_of_a_deleted_account_is_401()
    {
        await SignInAsync();
        _user.MarkDeleted(Guid.NewGuid(), Now);

        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
        Assert.True(_kit.RefreshTokens.Tokens[0].IsRevoked);
    }

    [Fact]
    public async Task Refresh_writes_the_current_access_stamp()
    {
        await SignInAsync();
        _user.ChangeRole(new Role("Administrator"), Now);

        await Refresh.HandleAsync(new RefreshSession(), default);

        Assert.Equal((_user.AccessStamp, "Administrator"), (_kit.Authenticator.Issued[^1].Stamp, _kit.Authenticator.Issued[^1].Role));
    }

    // --- IsAuthorized and logout ---

    [Fact]
    public async Task IsAuthorized_with_an_expired_jwt_renews_from_the_refresh_token()
    {
        await SignInAsync(rememberMe: true);
        // The browser was closed: the JWT cookie is gone, the persistent refresh cookie is not.
        _kit.Cookies.SignedInUserId = null;
        var handler = new AuthorizedHandler(_users, _kit.Cookies, _kit.Sessions, _kit.SessionsRepository, _time, Options.Create(new AdministrationConfiguration()));

        var result = await handler.HandleAsync(default);

        Assert.Equal(_user.Id, result?.Id);
        Assert.Equal(2, _kit.RefreshTokens.Tokens.Count);
        Assert.Single(_kit.Publisher.Published.OfType<AccountNoticeEmail>());
        Assert.Equal(1, _kit.Cookies.BrowserIdSets);
    }

    [Fact]
    public async Task IsAuthorized_of_a_guest_is_null()
    {
        var handler = new AuthorizedHandler(_users, _kit.Cookies, _kit.Sessions, _kit.SessionsRepository, _time, Options.Create(new AdministrationConfiguration()));
        Assert.Null(await handler.HandleAsync(default));
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token_and_removes_both_cookies()
    {
        await SignInAsync();
        var token = _kit.Cookies.RefreshToken;

        Assert.True(await new LogoutHandler(_kit.Sessions).HandleAsync(default));

        Assert.True(_kit.RefreshTokens.Tokens[0].IsRevoked);
        Assert.Null(_kit.Cookies.Cookie);
        Assert.Null(_kit.Cookies.RefreshToken);
        _kit.Cookies.RefreshToken = token;
        await Assert.ThrowsAsync<SessionExpiredException>(() => Refresh.HandleAsync(new RefreshSession(), default));
    }

    [Fact]
    public async Task Logout_only_ends_the_session_of_this_device()
    {
        await SignInAsync();
        var otherDevice = _kit.Cookies.RefreshToken;
        await SignInAsync();

        await new LogoutHandler(_kit.Sessions).HandleAsync(default);

        _kit.Cookies.RefreshToken = otherDevice;
        Assert.Equal(_user.Id, (await Refresh.HandleAsync(new RefreshSession(), default)).Id);
    }

    // --- sign-in limit (D-S3) ---

    [Fact]
    public async Task Five_failed_sign_ins_lock_the_address_for_five_minutes()
    {
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(password: FakePasswordManager.WrongPassword));
        }

        var error = await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => SignInAsync(password: FakePasswordManager.WrongPassword));
        Assert.Equal((429, "TOO_MANY_ATTEMPTS"), (error.StatusCode, error.Code));
        Assert.Equal(TimeSpan.FromMinutes(5), error.RetryAfter);
        Assert.Equal(300, error.Details["retryAfterSeconds"]);
        Assert.Equal([5], error.MessageArgs);

        // Even the right password is refused during the lockout, without a session.
        _time.Advance(TimeSpan.FromMinutes(4));
        var during = await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => SignInAsync());
        Assert.Equal(TimeSpan.FromMinutes(1), during.RetryAfter);
        Assert.Null(_kit.Cookies.RefreshToken);

        _time.Advance(TimeSpan.FromMinutes(1));
        await SignInAsync();
        Assert.NotNull(_kit.Cookies.RefreshToken);
    }

    [Fact]
    public async Task A_successful_sign_in_forgets_earlier_failures()
    {
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(password: FakePasswordManager.WrongPassword));
        }

        await SignInAsync();

        await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(password: FakePasswordManager.WrongPassword));
    }

    [Fact]
    public async Task Failures_older_than_the_window_are_not_counted()
    {
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(password: FakePasswordManager.WrongPassword));
        }

        _time.Advance(TimeSpan.FromMinutes(16));

        await Assert.ThrowsAsync<InvalidCredentialsException>(() => SignInAsync(password: FakePasswordManager.WrongPassword));
    }

    [Fact]
    public async Task Unknown_addresses_are_limited_the_same_way()
    {
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
                _kit.SignIn.HandleAsync(new SignIn("nobody@example.com", "x"), default));
        }

        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            _kit.SignIn.HandleAsync(new SignIn(" Nobody@Example.com ", "x"), default));
        // Another address is not affected.
        await SignInAsync();
    }
}
