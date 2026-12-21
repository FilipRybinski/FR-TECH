using System.Reflection;
using Identity.Api.Controllers;
using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Time.Testing;
using Shared.Core.Policies;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// Who may see and end which session (docs/ARCHITECTURE.md § 3.2 D-U7): the owner only, behind the signed-in policy, and
/// never through another account's id.
/// </summary>
public sealed class SessionPermissionTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeUserRepository _users = new();
    private readonly SessionKit _kit;
    private readonly _Identity _anna;
    private readonly _Identity _bartek;

    public SessionPermissionTests()
    {
        _kit = new SessionKit(_users, _time);
        _anna = _users.AddUser("anna@example.com");
        _bartek = _users.AddUser("bartek@example.com");
        foreach (var user in new[] { _anna, _bartek })
        {
            typeof(_Identity).GetProperty(nameof(_Identity.Role))!.SetValue(user, new Role("User"));
        }
    }

    private async Task<Guid> SignInAsync(_Identity user)
    {
        await _kit.SignIn.HandleAsync(new SignIn(user.Email, "password"), default);
        return _kit.SessionsRepository.Sessions[^1].Id;
    }

    // ---- the guest and the policy (the Gateway 200 / 401 proof is the live check in docs/HISTORY) ----

    [Theory]
    [InlineData(nameof(AccountController.Sessions))]
    [InlineData(nameof(AccountController.RevokeOtherSessions))]
    [InlineData("RevokeSession")]
    public void The_session_endpoints_need_a_signed_in_user(string action)
    {
        var method = typeof(AccountController).GetMethod(action)
            ?? throw new InvalidOperationException($"No endpoint {action}");

        var policy = typeof(AccountController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal(AuthPolicies.External, policy?.Policy);
        Assert.Null(method.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(method.GetCustomAttributes().OfType<HttpMethodAttribute>().SingleOrDefault());
    }

    [Fact]
    public void Only_the_documented_account_endpoints_are_open_to_guests()
    {
        var open = typeof(AccountController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
            .Select(m => m.Name)
            .Order();

        // Each of them is reached through a link or a code the guest holds, none of them lists or ends sessions.
        Assert.Equal(["CancelTwoFactorDisableByLink", "CheckTwoFactorDisable", "CheckTwoFactorDisableNotMe", "ConfirmAccountAction", "ConfirmEmailChange", "ConfirmTwoFactorDisableNotMe", "ReactivateAccount",
            "RequestEmailCode", "RequestTwoFactorDisableLink", "SignInTwoFactor", "SignInWithEmailCode", "StartTwoFactorDisable"], open);
    }

    // ---- two accounts ----

    [Fact]
    public async Task The_list_holds_only_the_sessions_of_the_account_that_asks()
    {
        var annas = await SignInAsync(_anna);
        var barteks = await SignInAsync(_bartek);
        await SignInAsync(_bartek);

        var forAnna = await new GetSessionsHandler(_kit.SessionsRepository, _kit.Actions).HandleAsync(new GetSessions(_anna.Id), default);
        var forBartek = await new GetSessionsHandler(_kit.SessionsRepository, _kit.Actions).HandleAsync(new GetSessions(_bartek.Id), default);

        Assert.Equal(annas, Assert.Single(forAnna).Id);
        Assert.Equal(2, forBartek.Count);
        Assert.Contains(forBartek, s => s.Id == barteks);
        Assert.DoesNotContain(forBartek, s => s.Id == annas);
    }

    [Fact]
    public async Task Ending_a_session_of_another_account_is_not_found_and_leaves_it_untouched()
    {
        var annas = await SignInAsync(_anna);
        await SignInAsync(_bartek);
        var handler = new RevokeSessionHandler(_kit.Actions);

        await Assert.ThrowsAsync<SessionNotFoundException>(() => handler.HandleAsync(new RevokeSession(_bartek.Id, annas), default));

        var session = _kit.SessionsRepository.Sessions.Single(s => s.Id == annas);
        Assert.Null(session.RevokedAt);
        Assert.False(_kit.RefreshTokens.Tokens.Single(t => t.UserId == _anna.Id).IsRevoked);
    }

    [Fact]
    public async Task Ending_the_other_sessions_never_reaches_another_account()
    {
        var annas = await SignInAsync(_anna);
        await SignInAsync(_bartek);
        await SignInAsync(_bartek);

        await new RevokeOtherSessionsHandler(_kit.Actions).HandleAsync(new RevokeOtherSessions(_bartek.Id), default);

        Assert.Null(_kit.SessionsRepository.Sessions.Single(s => s.Id == annas).RevokedAt);
        Assert.False(_kit.RefreshTokens.Tokens.Single(t => t.UserId == _anna.Id).IsRevoked);
    }
}
