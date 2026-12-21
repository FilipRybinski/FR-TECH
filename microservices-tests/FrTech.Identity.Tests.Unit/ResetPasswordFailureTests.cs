using ActionTokens.Contracts;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// A password reset whose helper services or whose own commit fail (plan §4.2, D5), on a real PostgreSQL: whatever fails, the password,
/// the stamp, the sessions and the outbox stay as they were. Component checks with test data; skipped without the local PostgreSQL.
/// </summary>
public sealed class ResetPasswordFailureTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly (ActionTokenPurpose, string) Key = (ActionTokenPurpose.PasswordReset, "reset-token");

    private async Task<(Guid UserId, Guid Stamp, TestDevice A, TestDevice B, FakeActionTokensClient Tokens)> ArrangeAsync()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await using (var db = database.NewContext())
        {
            await db.Identities.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmedAt, DateTime.UtcNow));
        }

        var stamp = await database.StampAsync(userId);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[Key] = userId;
        tokens.Stamps[Key] = stamp;
        return (userId, stamp, a, b, tokens);
    }

    private PostgresRequest Request(IInterceptor? fault = null)
    {
        var gate = new CommitGate();
        var db = fault is null ? database.NewContext(gate) : database.NewContext(gate, fault);
        return new PostgresRequest(db, gate, null, dbOutbox: true);
    }

    private static ResetPasswordHandler Handler(PostgresRequest request, FakeActionTokensClient tokens) =>
        new(tokens, new PostgresAccountRepository(request.Db), request.Actions, new FakePasswordManager(),
            new UnitOfWork(request.Db), request.BrowserScope, request.TwoFactor, request.Throttle);

    private async Task AssertUntouchedAsync(Guid userId, Guid stamp, TestDevice a, TestDevice b, string password, int outbox)
    {
        Assert.Equal(password, await database.PasswordAsync(userId));
        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.False(await database.SessionRevokedAsync(a.SessionId));
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(a.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(b.SessionId));
        Assert.Equal(outbox, await database.OutboxCountAsync());
        await using var db = database.NewContext();
        Assert.Equal(2, await db.KnownBrowsers.CountAsync(row => row.UserId == userId));
    }

    [PostgresTheory]
    [InlineData("check")]
    [InlineData("consume")]
    public async Task While_ActionTokens_is_down_nothing_changes_and_the_same_link_works_afterwards(string where)
    {
        var (userId, stamp, a, b, tokens) = await ArrangeAsync();
        var password = await database.PasswordAsync(userId);
        var outbox = await database.OutboxCountAsync();
        tokens.UnavailableAtCheck = where == "check";
        tokens.UnavailableAtConsume = where == "consume";

        await using (var failing = Request())
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => Handler(failing, tokens).HandleAsync(new ResetPassword("reset-token", "new-password-1"), default));
            Assert.Equal(0, failing.Cookies.BrowserIdSets);
        }

        await AssertUntouchedAsync(userId, stamp, a, b, password, outbox);
        Assert.True(tokens.Valid.ContainsKey(Key));

        tokens.UnavailableAtCheck = tokens.UnavailableAtConsume = false;
        await using var retry = Request();
        await Handler(retry, tokens).HandleAsync(new ResetPassword("reset-token", "new-password-1"), default);
        Assert.Equal("hashed:new-password-1", await database.PasswordAsync(userId));
        Assert.NotEqual(stamp, await database.StampAsync(userId));
        Assert.True(await database.SessionRevokedAsync(a.SessionId));
        var browserId = Assert.IsType<string>(retry.Cookies.BrowserId);
        await using var read = database.NewContext();
        var known = await read.KnownBrowsers.SingleAsync(row => row.UserId == userId);
        Assert.Equal(BrowserId.Hash(browserId), known.BrowserHash);
        var email = await read.Identities.Where(user => user.Id == userId).Select(user => user.Email).SingleAsync();
        var options = Options.Create(new SignInThrottlingConfiguration());
        var time = TimeProvider.System;
        var attempts = new PostgresSignInAttemptRepository(read);
        for (var slot = 0; slot < options.Value.MaxFailedAttempts; slot++)
        {
            await attempts.ReserveAsync(email, time.GetUtcNow().UtcDateTime, options.Value.FailureWindow,
                options.Value.MaxFailedAttempts, options.Value.LockoutDuration, default);
        }

        var cookies = new FakeHttpContextTokenService();
        var throttle = new SignInThrottle(attempts, time, options,
            new KnownBrowserScope(cookies, new PostgresKnownBrowserRepository(read), time));
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            throttle.ReserveAsync(SignInCounter.Password, email, default));
        cookies.BrowserId = browserId;
        var attempt = await throttle.ReserveAsync(SignInCounter.Password, email, default);
        Assert.NotEqual(email, attempt.Key);
    }

    /// <summary>
    /// ActionTokens consumed the link but its answer was lost, or Identity's commit failed after the consume: the account is
    /// unchanged and the link is spent; the next reset email issues a new link that works.
    /// </summary>
    [PostgresTheory]
    [InlineData("lost-response")]
    [InlineData("commit-error")]
    public async Task A_link_that_was_consumed_without_the_change_leaves_the_account_untouched_and_a_new_link_works(string failure)
    {
        var (userId, stamp, a, b, tokens) = await ArrangeAsync();
        var password = await database.PasswordAsync(userId);
        var outbox = await database.OutboxCountAsync();
        tokens.LoseConsumeResponse = failure == "lost-response";

        await using (var failing = Request(failure == "commit-error" ? new CommitFault() : null))
        {
            await Assert.ThrowsAsync(failure == "commit-error" ? typeof(InvalidOperationException) : typeof(HttpRequestException),
                () => Handler(failing, tokens).HandleAsync(new ResetPassword("reset-token", "new-password-1"), default));
            Assert.Equal(0, failing.Cookies.BrowserIdSets);
        }

        await AssertUntouchedAsync(userId, stamp, a, b, password, outbox);
        Assert.False(tokens.Valid.ContainsKey(Key), "the link is spent in ActionTokens");

        tokens.LoseConsumeResponse = false;
        await using (var again = Request())
        {
            await Assert.ThrowsAsync<InvalidAccountLinkException>(() => Handler(again, tokens).HandleAsync(new ResetPassword("reset-token", "new-password-1"), default));
        }

        await AssertUntouchedAsync(userId, stamp, a, b, password, outbox);
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "second-token")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "second-token")] = stamp;
        await using var fresh = Request();
        await Handler(fresh, tokens).HandleAsync(new ResetPassword("second-token", "new-password-2"), default);
        Assert.Equal("hashed:new-password-2", await database.PasswordAsync(userId));
    }
}
