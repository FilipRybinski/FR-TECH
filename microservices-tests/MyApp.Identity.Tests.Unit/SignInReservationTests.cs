using System.Collections.Concurrent;
using Identity.Application.Account;
using Identity.Core.DTO;
using Identity.Core.Entities;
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
    [InlineData("settings-code")]
    [InlineData("mixed")]
    public async Task Credential_handlers_share_the_postgres_verification_budget(string entry)
    {
        string[] paths = ["password", "code", "authenticator", "recovery", "settings", "settings-code"];
        var key = Key();
        var time = new FakeTimeProvider(Now);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var verified = new ConcurrentDictionary<string, int>();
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
            // Every real verification of the path is counted where it happens, not inferred from the answers.
            void Count() => verified.AddOrUpdate(path, 1, (_, count) => count + 1);
            kit.Passwords.OnVerify = Count;
            kit.SignInCodes.OnVerification = Count;
            kit.Protector.OnUnprotect = path == "authenticator" ? Count : null;
            if (path == "recovery")
            {
                typeof(_Identity).GetProperty(nameof(_Identity.RecoveryCodes))!.SetValue(user, new CountingRecoveryCodes(Count));
            }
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
                "settings-code" => new AccountActions(kit.Accounts, kit.SessionsRepository, kit.Sessions, throttle,
                        kit.Passwords, kit.Publisher, kit.UnitOfWork, time, Options.Create(kit.Links))
                    .VerifyCodeAsync<int>(user, () =>
                    {
                        Count();
                        return null;
                    }, default),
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
        // 50 calls reached the handlers, but only the 5 that got a reservation verified anything: at most 5 per path and
        // 5 in total in the mixed case. A verification moved before the reservation would show 50 here.
        Assert.All(verified, pair => Assert.True(pair.Value <= Limit, $"{pair.Key}: {pair.Value} verifications"));
        Assert.Equal(Limit, verified.Values.Sum());
        if (entry != "mixed")
        {
            Assert.Equal(Limit, verified[entry]);
        }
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

    [PostgresFact]
    public async Task Late_release_and_clear_cannot_touch_a_finished_or_a_newer_lockout()
    {
        var key = Key();
        await using var db = database.NewContext();
        var repository = new PostgresSignInAttemptRepository(db);
        var first = new List<SignInReservation>();
        for (var slot = 0; slot < Limit; slot++)
        {
            first.Add(await ReserveAsync(repository, key, Now));
        }

        // The first lockout is over: a late return or clear of its attempts changes nothing.
        var over = Now + Lockout;
        var before = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        foreach (var attempt in first)
        {
            await repository.ReleaseAsync(key, attempt.Number, over, Window, clearEarlier: false, default);
            await repository.ReleaseAsync(key, attempt.Number, over, Window, clearEarlier: true, default);
        }
        db.ChangeTracker.Clear();
        var after = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        Assert.Equal(before.Reservations, after.Reservations);
        Assert.Equal(before.LockedUntil, after.LockedUntil);

        // A new lockout began: late work of the old series cannot shorten it or remove its attempts.
        var second = new List<SignInReservation>();
        for (var slot = 0; slot < Limit; slot++)
        {
            second.Add(await ReserveAsync(repository, key, over));
        }
        Assert.All(second, attempt => Assert.NotEqual(0, attempt.Number));
        foreach (var attempt in first)
        {
            await repository.ReleaseAsync(key, attempt.Number, over, Window, clearEarlier: false, default);
            await repository.ReleaseAsync(key, attempt.Number, over, Window, clearEarlier: true, default);
        }
        db.ChangeTracker.Clear();
        var current = await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key);
        Assert.Equal(second.Select(attempt => attempt.Number), current.Reservations);
        Assert.Equal(over + Lockout, current.LockedUntil);
        Assert.Equal(over + Lockout, await repository.GetLockedUntilAsync(key, over, default));
    }

    [PostgresTheory]
    [InlineData("password", true)]
    [InlineData("password", false)]
    [InlineData("code", true)]
    [InlineData("code", false)]
    [InlineData("authenticator", true)]
    [InlineData("authenticator", false)]
    [InlineData("settings", true)]
    [InlineData("settings", false)]
    public async Task A_cancelled_or_failed_verification_keeps_its_reservation(string path, bool cancel)
    {
        var key = Key();
        var time = new FakeTimeProvider(Now);
        await using var db = database.NewContext();
        var throttle = new SignInThrottle(new PostgresSignInAttemptRepository(db), time,
            Options.Create(new SignInThrottlingConfiguration()));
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
        using var cancellation = new CancellationTokenSource();
        void Break() => throw (cancel ? new OperationCanceledException(cancellation.Token) : new InvalidOperationException("boom"));
        Action? armed = null;
        kit.Passwords.OnVerify = () => armed?.Invoke();
        kit.SignInCodes.OnVerification = () => armed?.Invoke();
        kit.Protector.OnUnprotect = () => armed?.Invoke();
        armed = Break;

        Task Run() => path switch
        {
            "password" => new SignInHandler(kit.Flow, throttle, kit.Passwords, kit.Accounts, users, time)
                .HandleAsync(new SignIn(key, FakePasswordManager.WrongPassword, false), cancellation.Token),
            "code" => new SignInWithEmailCodeHandler(kit.Flow, throttle, kit.Codes, kit.Accounts, time)
                .HandleAsync(new SignInWithEmailCode(key, "999999"), cancellation.Token),
            "settings" => new AccountActions(kit.Accounts, kit.SessionsRepository, kit.Sessions, throttle,
                    kit.Passwords, kit.Publisher, kit.UnitOfWork, time, Options.Create(kit.Links))
                .EnsurePasswordAsync(user, FakePasswordManager.WrongPassword, cancellation.Token),
            _ => new SignInTwoFactorHandler(kit.Tickets, kit.Accounts, new TwoFactorCodes(kit.Protector, time),
                    throttle, kit.Flow, kit.UnitOfWork, time)
                .HandleAsync(new SignInTwoFactor(challenge, wrong, null), cancellation.Token),
        };

        var thrown = await Record.ExceptionAsync(Run);
        Assert.IsType(cancel ? typeof(OperationCanceledException) : typeof(InvalidOperationException), thrown);
        Assert.Null(kit.Cookies.Cookie);

        db.ChangeTracker.Clear();
        var row = await db.SignInAttempts.AsNoTracking().SingleAsync(attempt => attempt.Key == key);
        Assert.Single(row.Reservations);
        Assert.Equal(1, row.FailedCount);

        // The lost attempt stays counted: four more wrong tries are the whole rest of the budget.
        armed = null;
        for (var next = 0; next < Limit - 1; next++)
        {
            await Record.ExceptionAsync(Run);
        }
        db.ChangeTracker.Clear();
        Assert.NotNull(await new PostgresSignInAttemptRepository(db).GetLockedUntilAsync(key, Now, default));
    }

    [PostgresFact]
    public async Task A_good_password_between_wrong_two_factor_codes_does_not_clear_them()
    {
        var key = Key();
        var time = new FakeTimeProvider(Now);
        await using var db = database.NewContext();
        var throttle = new SignInThrottle(new PostgresSignInAttemptRepository(db), time,
            Options.Create(new SignInThrottlingConfiguration()));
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
        var passwords = 0;
        var codes = 0;
        kit.Passwords.OnVerify = () => passwords++;
        kit.Protector.OnUnprotect = () => codes++;
        var password = new SignInHandler(kit.Flow, throttle, kit.Passwords, kit.Accounts, users, time);
        var second = new SignInTwoFactorHandler(kit.Tickets, kit.Accounts, new TwoFactorCodes(kit.Protector, time),
            throttle, kit.Flow, kit.UnitOfWork, time);

        Task<SignInOutcome> GoodPassword() => password.HandleAsync(new SignIn(key, "fixture-password", false), default);
        Task<SignInOutcome> WrongCode() => second.HandleAsync(new SignInTwoFactor(challenge, wrong, null), default);

        // password, code, password, code, password: five reservations; the good passwords give theirs back.
        for (var round = 0; round < 2; round++)
        {
            Assert.NotNull(await GoodPassword());
            await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(WrongCode);
        }
        Assert.NotNull(await GoodPassword());
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(WrongCode);
        db.ChangeTracker.Clear();
        Assert.Equal(3, (await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key)).Reservations.Length);

        // The wrong codes were never cleared by the good passwords: two more reach the limit and lock the address.
        await Assert.ThrowsAsync<InvalidTwoFactorCodeException>(WrongCode);
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(WrongCode);
        var verifiedCodes = codes;
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(GoodPassword);
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(WrongCode);
        Assert.Equal(verifiedCodes, codes);
        Assert.Equal(3, passwords); // the fourth, locked one was refused without a check
        Assert.Null(kit.Cookies.Cookie);
    }

    [PostgresFact]
    public async Task A_good_password_in_settings_does_not_clear_wrong_codes_of_other_paths()
    {
        var key = Key();
        var time = new FakeTimeProvider(Now);
        await using var db = database.NewContext();
        var throttle = new SignInThrottle(new PostgresSignInAttemptRepository(db), time,
            Options.Create(new SignInThrottlingConfiguration()));
        var users = new FakeUserRepository();
        var kit = new SessionKit(users, time);
        var user = users.AddUser(key);
        var settings = new AccountActions(kit.Accounts, kit.SessionsRepository, kit.Sessions, throttle,
            kit.Passwords, kit.Publisher, kit.UnitOfWork, time, Options.Create(kit.Links));
        var password = new SignInHandler(kit.Flow, throttle, kit.Passwords, kit.Accounts, users, time);

        for (var wrongTry = 0; wrongTry < Limit - 1; wrongTry++)
        {
            await Assert.ThrowsAsync<InvalidCredentialsException>(() =>
                password.HandleAsync(new SignIn(key, FakePasswordManager.WrongPassword, false), default));
            await settings.EnsurePasswordAsync(user, "fixture-password", default);
        }

        db.ChangeTracker.Clear();
        Assert.Equal(Limit - 1, (await db.SignInAttempts.AsNoTracking().SingleAsync(row => row.Key == key)).Reservations.Length);
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            password.HandleAsync(new SignIn(key, FakePasswordManager.WrongPassword, false), default));
    }

    private sealed class CountingRecoveryCodes(Action onRead) : ICollection<TwoFactorRecoveryCode>
    {
        public int Count => 0;
        public bool IsReadOnly => false;
        public void Add(TwoFactorRecoveryCode item) { }
        public void Clear() { }
        public bool Contains(TwoFactorRecoveryCode item) => false;
        public void CopyTo(TwoFactorRecoveryCode[] array, int arrayIndex) { }
        public bool Remove(TwoFactorRecoveryCode item) => false;

        public IEnumerator<TwoFactorRecoveryCode> GetEnumerator()
        {
            onRead();
            return Enumerable.Empty<TwoFactorRecoveryCode>().GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static Task<SignInReservation> ReserveAsync(ISignInAttemptRepository repository, string key, DateTime at) =>
        repository.ReserveAsync(key, at, Window, Limit, Lockout, default);

    private static string Key() => $"reservation-{Guid.NewGuid():N}@example.test";
}
