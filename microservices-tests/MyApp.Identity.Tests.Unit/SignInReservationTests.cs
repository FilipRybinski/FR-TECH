using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Identity.Tests.Unit;

public sealed class SignInReservationTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(5);
    private const int Limit = 5;

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Locked_sign_in_refuses_password_and_email_code_before_reading_the_account(bool hasAccount)
    {
        var key = Key();
        await using var db = database.NewContext();
        var repository = new PostgresSignInAttemptRepository(db);
        for (var slot = 0; slot < Limit; slot++)
        {
            await ReserveAsync(repository, key, Now);
        }

        var time = new FakeTimeProvider(Now);
        var users = new FakeUserRepository();
        if (hasAccount)
        {
            users.AddUser(key);
        }
        var kit = new SessionKit(users, time);
        var throttle = new SignInThrottle(repository, time, Options.Create(new SignInThrottlingConfiguration()));
        var password = new SignInHandler(kit.Flow, throttle, kit.Passwords, kit.Accounts, users, time);
        var code = new SignInWithEmailCodeHandler(kit.Flow, throttle, kit.Codes, kit.Accounts, time);

        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            password.HandleAsync(new SignIn(key, "fixture-password"), default));
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            code.HandleAsync(new SignInWithEmailCode(key, "123456"), default));
        Assert.Equal(0, kit.Accounts.SignInReads);
    }

    [PostgresTheory]
    [InlineData("password")]
    [InlineData("code")]
    [InlineData("authenticator")]
    [InlineData("recovery")]
    [InlineData("settings")]
    [InlineData("mixed")]
    public async Task Credential_handlers_share_the_postgres_verification_budget(string entry)
    {
        string[] paths = ["password", "code", "authenticator", "recovery", "settings"];
        var key = Key();
        var time = new FakeTimeProvider(Now);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = Enumerable.Range(0, 50).Select(async index =>
        {
            await using var db = database.NewContext();
            var repository = new PostgresSignInAttemptRepository(db);
            var throttle = new SignInThrottle(repository, time, Options.Create(new SignInThrottlingConfiguration()));
            var users = new FakeUserRepository();
            var kit = new SessionKit(users, time);
            var user = users.AddUser(key);
            var secret = Totp.NewSecret();
            user.StartTwoFactorSetup(kit.Protector.Protect(secret), Now);
            user.EnableTwoFactor(0, [], Now);
            var challenge = kit.Tickets.Issue(SignInTicketPurpose.TwoFactor,
                new SignInTicket(user.Id, false, "password", user.AccessStamp), Window);
            var acceptable = Enumerable.Range(-1, 3).Select(offset => Totp.CodeAt(secret, Now.AddSeconds(30 * offset))).ToHashSet();
            var wrong = new[] { "000000", "100000", "200000", "300000" }.First(code => !acceptable.Contains(code));
            var path = entry == "mixed" ? paths[index % paths.Length] : entry;
            await ready.Task;

            var outcome = await Record.ExceptionAsync(() => path switch
            {
                "password" => new SignInHandler(kit.Flow, throttle, kit.Passwords, kit.Accounts, users, time)
                    .HandleAsync(new SignIn(key, FakePasswordManager.WrongPassword, false), default),
                "code" => new SignInWithEmailCodeHandler(kit.Flow, throttle, kit.Codes, kit.Accounts, time)
                    .HandleAsync(new SignInWithEmailCode(key, "999999"), default),
                "settings" => new AccountActions(kit.Accounts, kit.SessionsRepository, kit.Sessions, throttle,
                        kit.Passwords, kit.Publisher, kit.UnitOfWork, time, Options.Create(kit.Links))
                    .EnsurePasswordAsync(user, FakePasswordManager.WrongPassword, default),
                _ => new SignInTwoFactorHandler(kit.Tickets, kit.Accounts, new TwoFactorCodes(kit.Protector, time),
                        throttle, kit.Flow, kit.UnitOfWork, time)
                    .HandleAsync(path == "authenticator"
                        ? new SignInTwoFactor(challenge, wrong, null)
                        : new SignInTwoFactor(challenge, null, RecoveryCodes.Generate().First()), default),
            });
            Assert.Null(kit.Cookies.Cookie);
            Assert.True(outcome is TooManySignInAttemptsException or InvalidCredentialsException
                or InvalidSignInCodeException or InvalidTwoFactorCodeException or InvalidPasswordException,
                $"Unexpected handler outcome: {outcome?.GetType().Name ?? "success"}");
            return outcome is TooManySignInAttemptsException;
        }).ToArray();
        ready.SetResult();

        var outcomes = await Task.WhenAll(calls);
        Assert.Equal(46, outcomes.Count(locked => locked));
        await using var read = database.NewContext();
        var row = await read.SignInAttempts.AsNoTracking().SingleAsync(attempt => attempt.Key == key);
        Assert.Equal(Limit, row.Reservations.Length);
        Assert.Equal(Now + Lockout, row.LockedUntil);
    }

    [PostgresFact]
    public async Task Independent_connections_share_one_budget_and_open_a_new_series_after_expiry()
    {
        var key = Key();
        await AssertBudgetAsync(Now);
        await AssertBudgetAsync(Now + Lockout);

        async Task AssertBudgetAsync(DateTime at)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = Enumerable.Range(0, 50).Select(async _ =>
            {
                await using var db = database.NewContext();
                await ready.Task;
                return await ReserveAsync(new PostgresSignInAttemptRepository(db), key, at);
            }).ToArray();
            ready.SetResult();

            var results = await Task.WhenAll(work);
            Assert.Equal(Limit, results.Count(result => result.Number != 0));
            Assert.Single(results, result => result.Number != 0 && result.LockedUntil == at + Lockout);
            Assert.All(results.Where(result => result.Number == 0),
                result => Assert.Equal(at + Lockout, result.LockedUntil));
        }
    }

    [PostgresFact]
    public async Task Clearing_an_earlier_attempt_preserves_newer_attempts_and_their_lock()
    {
        var key = Key();
        await using var db = database.NewContext();
        var repository = new PostgresSignInAttemptRepository(db);
        var first = await ReserveAsync(repository, key, Now);
        var second = await ReserveAsync(repository, key, Now);
        var third = await ReserveAsync(repository, key, Now);
        var fourth = await ReserveAsync(repository, key, Now);
        var fifth = await ReserveAsync(repository, key, Now);

        await repository.ReleaseAsync(key, second.Number, Now, Window, clearEarlier: true, default);
        await repository.ReleaseAsync(key, first.Number, Now, Window, clearEarlier: false, default);

        var stillLocked = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        Assert.Equal([third.Number, fourth.Number, fifth.Number], stillLocked.Reservations);
        Assert.Equal(fifth.Number, stillLocked.LockReservation);
        Assert.Equal(Now + Lockout, stillLocked.LockedUntil);

        await repository.ReleaseAsync(key, fifth.Number, Now, Window, clearEarlier: false, default);
        var unlocked = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        Assert.Equal([third.Number, fourth.Number], unlocked.Reservations);
        Assert.Equal(2, unlocked.FailedCount);
        Assert.Null(unlocked.LockedUntil);
    }

    [PostgresFact]
    public async Task Stale_releases_do_not_modify_new_windows_or_recreated_rows()
    {
        var key = Key();
        await using var db = database.NewContext();
        var repository = new PostgresSignInAttemptRepository(db);
        var expired = await ReserveAsync(repository, key, Now);
        var reopenedAt = Now + Window + TimeSpan.FromSeconds(1);
        var current = await ReserveAsync(repository, key, reopenedAt);

        await repository.ReleaseAsync(key, expired.Number, reopenedAt, Window, clearEarlier: false, default);
        await repository.ReleaseAsync(key, expired.Number, reopenedAt, Window, clearEarlier: true, default);
        var newWindow = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        Assert.Equal([current.Number], newWindow.Reservations);

        var recreatedAt = reopenedAt + Window + TimeSpan.FromSeconds(1);
        await repository.DeleteStaleAsync(recreatedAt - Window, recreatedAt, default);
        var recreated = await ReserveAsync(repository, key, recreatedAt);

        await repository.ReleaseAsync(key, current.Number, recreatedAt, Window, clearEarlier: false, default);
        await repository.ReleaseAsync(key, current.Number, recreatedAt, Window, clearEarlier: true, default);
        var newRow = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        Assert.Equal([recreated.Number], newRow.Reservations);
    }

    [PostgresFact]
    public async Task An_unreturned_reservation_keeps_its_lock_until_the_deadline()
    {
        var key = Key();
        await using var db = database.NewContext();
        var repository = new PostgresSignInAttemptRepository(db);
        var first = await repository.ReserveAsync(key, Now, Window, 1, Lockout, default);
        Assert.NotEqual(0, first.Number);
        Assert.Equal(Now + Lockout, first.LockedUntil);
        Assert.Equal(0, (await ReserveAsync(repository, key, Now)).Number);

        await repository.ReleaseAsync(key, first.Number, Now, Window, clearEarlier: true, default);
        Assert.Null(await repository.GetLockedUntilAsync(key, Now, default));
        var abandoned = await repository.ReserveAsync(key, Now, Window, 1, Lockout, default);
        Assert.NotEqual(0, abandoned.Number);
        Assert.Equal(Now + Lockout, await repository.GetLockedUntilAsync(key, Now + TimeSpan.FromMinutes(1), default));
        Assert.Null(await repository.GetLockedUntilAsync(key, Now + Lockout, default));
    }

    [PostgresFact]
    public async Task Migration_down_and_up_keep_unexpired_legacy_counts_and_lockouts()
    {
        const string previous = "20261215124508_AuthorizeSignInCodeRequests";
        var countedKey = Key();
        var lockedKey = Key();
        await using var db = database.NewContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignInAttempts" ("Key", "FailedCount", "WindowStartedAt", "LockedUntil")
            VALUES ({countedKey}, 3, {Now}, NULL), ({lockedKey}, 0, {Now}, {Now + Lockout})
            """);

        for (var pass = 0; pass < 2; pass++)
        {
            await migrator.MigrateAsync();
            var counted = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == countedKey);
            Assert.Equal(3, counted.FailedCount);
            Assert.Equal([0L, 0L, 0L], counted.Reservations);
            var repository = new PostgresSignInAttemptRepository(db);
            Assert.Equal(Now + Lockout, await repository.GetLockedUntilAsync(lockedKey, Now, default));

            if (pass == 0)
            {
                await migrator.MigrateAsync(previous);
            }
        }
    }

    private static Task<SignInReservation> ReserveAsync(ISignInAttemptRepository repository, string key, DateTime at) =>
        repository.ReserveAsync(key, at, Window, Limit, Lockout, default);

    private static string Key() => $"reservation-{Guid.NewGuid():N}@example.test";
}
