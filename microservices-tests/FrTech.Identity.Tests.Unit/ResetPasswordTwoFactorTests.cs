using ActionTokens.Contracts;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Security;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// KON-R02 on a real PostgreSQL: a reset of an account with two-step verification needs a code. The failed attempt is counted although the
/// transaction rolls back, and one recovery code cannot serve two resets at once. Synthetic data; skipped without the local PostgreSQL.
/// </summary>
public sealed class ResetPasswordTwoFactorTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private async Task<(Guid UserId, string Email, string Recovery, FakeActionTokensClient Tokens)> ArrangeAsync(params string[] links)
    {
        var (userId, _, _) = await database.TwoDevicesAsync();
        var recovery = RecoveryCodes.Generate().First();
        string email;
        await using (var db = database.NewContext())
        {
            await db.Identities.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmedAt, DateTime.UtcNow));
            var user = await db.Identities.Include(u => u.RecoveryCodes).SingleAsync(u => u.Id == userId);
            user.StartTwoFactorSetup("protected-secret", DateTime.UtcNow);
            user.EnableTwoFactor(0, [RecoveryCodes.Hash(recovery)], DateTime.UtcNow);
            await db.SaveChangesAsync();
            email = user.Email;
        }

        var stamp = await database.StampAsync(userId);
        var tokens = new FakeActionTokensClient();
        foreach (var link in links)
        {
            tokens.Valid[(ActionTokenPurpose.PasswordReset, link)] = userId;
            tokens.Stamps[(ActionTokenPurpose.PasswordReset, link)] = stamp;
        }

        return (userId, email, recovery, tokens);
    }

    private PostgresRequest Request() => new(database.NewContext(new CommitGate()), new CommitGate(), null, dbOutbox: true);

    private static ResetPasswordHandler Handler(PostgresRequest request, FakeActionTokensClient tokens) =>
        new(tokens, new PostgresAccountRepository(request.Db), request.Actions, new FakePasswordManager(),
            new UnitOfWork(request.Db), request.BrowserScope, request.TwoFactor, request.Throttle);

    private async Task<int> FailuresAsync(string email)
    {
        await using var db = database.NewContext();
        var key = SignInThrottle.KeyFor(SignInCounter.TwoFactor, email);
        return await db.SignInAttempts.Where(a => a.Key == key).Select(a => a.FailedCount).SingleOrDefaultAsync();
    }

    [PostgresFact]
    public async Task A_wrong_code_rolls_the_reset_back_but_the_attempt_stays_counted()
    {
        var (userId, email, _, tokens) = await ArrangeAsync("l1");
        var password = await database.PasswordAsync(userId);
        var stamp = await database.StampAsync(userId);

        await using (var request = Request())
        {
            var wrong = await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(() =>
                Handler(request, tokens).HandleAsync(new ResetPassword("l1", "new-password-1", "ABCD-EFGH"), default));
            // The reset page says how many tries are left: the same counter as the sign-in, one failure is already counted.
            Assert.True(wrong.Details!["attemptsLeft"] is int left and >= 0);
        }

        Assert.Equal(password, await database.PasswordAsync(userId));
        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.Equal(1, await FailuresAsync(email));
        Assert.True(tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "l1")));
    }

    [PostgresFact]
    public async Task Without_a_code_nothing_changes_and_no_attempt_is_counted()
    {
        var (userId, email, _, tokens) = await ArrangeAsync("l1");
        var password = await database.PasswordAsync(userId);

        await using (var request = Request())
        {
            await Assert.ThrowsAsync<TwoFactorStepRequiredException>(() =>
                Handler(request, tokens).HandleAsync(new ResetPassword("l1", "new-password-1"), default));
        }

        Assert.Equal(password, await database.PasswordAsync(userId));
        Assert.Equal(0, await FailuresAsync(email));
    }

    [PostgresFact]
    public async Task A_recovery_code_resets_the_password_closes_sessions_and_is_spent()
    {
        var (userId, email, recovery, tokens) = await ArrangeAsync("l1");
        var stamp = await database.StampAsync(userId);

        await using (var request = Request())
        {
            await Handler(request, tokens).HandleAsync(new ResetPassword("l1", "new-password-1", recovery), default);
        }

        Assert.Equal("hashed:new-password-1", await database.PasswordAsync(userId));
        Assert.NotEqual(stamp, await database.StampAsync(userId));
        Assert.False(tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "l1")));
        Assert.Equal(0, await FailuresAsync(email));
        await using var db = database.NewContext();
        Assert.All(await db.Identities.Where(u => u.Id == userId).SelectMany(u => u.RecoveryCodes).ToListAsync(), c => Assert.NotNull(c.UsedAt));
    }

    [PostgresFact]
    public async Task Two_parallel_resets_with_the_same_recovery_code_let_exactly_one_through()
    {
        var (userId, _, recovery, tokens) = await ArrangeAsync("l1", "l2");

        async Task<bool> TryAsync(string link, string password)
        {
            await using var request = Request();
            try
            {
                await Handler(request, tokens).HandleAsync(new ResetPassword(link, password, recovery), default);
                return true;
            }
            catch (InvalidAccountLinkException)
            {
                return false;
            }
            catch (InvalidTwoFactorCodeException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(TryAsync("l1", "first-password-1"), TryAsync("l2", "second-password-1"));

        Assert.Equal(1, results.Count(r => r));
        Assert.Contains(await database.PasswordAsync(userId), new[] { "hashed:first-password-1", "hashed:second-password-1" });
    }
}
