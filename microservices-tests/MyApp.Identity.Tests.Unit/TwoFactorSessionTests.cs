using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL.Repositories;
using Shared.Core.Access;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace MyApp.Identity.Tests.Unit;

/// <summary>
/// A session must match the two-step state its sign-in was decided on (P2). Switching two-step verification on does not renew the
/// access stamp, so the session transaction compares the activation time under the same row lock that checks the stamp. Real
/// handlers and repositories on a real PostgreSQL; the change runs on a separate connection at a fixed point, recognised by the
/// statement it follows (K0 before the read that decides, K1 after it and before the reload in StartAsync, K2 after the last
/// sign-in time was written and before the session transaction). Synthetic data; skipped without the local PostgreSQL.
/// </summary>
public sealed class TwoFactorSessionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly string CurrentTerms = new TermsConfiguration().CurrentVersion;
    private const string Secret = "JBSWY3DPEHPK3PXP";

    public enum Way { Password, Code, SignUp }

    public static TheoryData<Way> Ways => new() { Way.Password, Way.Code, Way.SignUp };

    private static string Email() => $"twofactor-{Guid.NewGuid():N}@example.com";

    // ---- the change at a fixed point ----

    /// <summary>Runs <see cref="Change"/> once at the point (K0, K1 or K2), on the statement that marks it.</summary>
    private sealed class Point(string name, bool signUp, int reloadRead)
    {
        public string Name => name;
        public bool SignUp => signUp;
        public int ReloadRead => reloadRead;
        private bool _armed, _baseReached, _activation;
        private int _reads;

        public Func<Task> Change { get; set; } = () => Task.CompletedTask;
        public int Fired { get; private set; }
        public IInterceptor[] Interceptors => [new Commands(this), new Transactions(this)];

        /// <summary>Counting starts here: the preparation of the test (issuing the code) is not part of the sign-in.</summary>
        public void Arm()
        {
            _armed = true;
            _reads = 0;
            _activation = false;
            _baseReached = !signUp;
        }

        private async Task FireAsync()
        {
            Fired++;
            await Change();
        }

        private static bool IsPlainRead(string sql) =>
            sql.StartsWith("SELECT", StringComparison.Ordinal) && sql.Contains("FROM \"Identities\"", StringComparison.Ordinal)
            && !sql.Contains("FOR SHARE", StringComparison.Ordinal) && !sql.Contains("FOR UPDATE", StringComparison.Ordinal);

        private sealed class Commands(Point p) : DbCommandInterceptor
        {
            public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
                CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                var sql = command.CommandText;
                if (p._armed && p._baseReached && IsPlainRead(sql))
                {
                    p._reads++;
                    if (p.Fired == 0 && ((p.Name == "K0" && p._reads == 1) || (p.Name == "K1" && p._reads == p.ReloadRead)))
                    {
                        await p.FireAsync();
                    }
                }

                return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
                InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                if (p._armed && command.CommandText.Contains("SET \"ConsumedAt\"", StringComparison.Ordinal)) p._activation = true;
                return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
            }
        }

        private sealed class Transactions(Point p) : DbTransactionInterceptor
        {
            public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                await base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
                if (p.SignUp && p._armed && p._activation && !p._baseReached)
                {
                    // The activation of a new account committed: the second read of the sign-in is the next one.
                    p._baseReached = true;
                    if (p.Name == "K0" && p.Fired == 0) await p.FireAsync();
                }
            }

            public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
                TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
                CancellationToken cancellationToken = default)
            {
                if (p.Name == "K2" && p is { _armed: true, _baseReached: true, Fired: 0 } && p._reads >= p.ReloadRead) await p.FireAsync();
                return await base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
            }
        }
    }

    /// <summary>Arms a held commit when the session transaction takes its lock (the code paths have earlier transactions).</summary>
    private sealed class LockGate : DbCommandInterceptor
    {
        public CommitGate Gate { get; } = new();
        public int Armed { get; private set; }
        public IInterceptor[] Interceptors => [this, Gate];
        public Action? Release { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FOR SHARE", StringComparison.Ordinal)
                && command.CommandText.Contains("\"TwoFactorEnabledAt\"", StringComparison.Ordinal) && Armed++ == 0)
            {
                Release = Gate.Hold();
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // ---- accounts ----

    private async Task<Guid> RoleIdAsync()
    {
        await using var db = database.NewContext();
        return (await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User")).Id;
    }

    private async Task SeedAsync(string email, string? recovery = null, string? secret = null, Action<_Identity>? more = null)
    {
        var now = DateTime.UtcNow;
        await using var db = database.NewContext();
        var account = new _Identity(email, "hashed:password", await RoleIdAsync(), "1", now);
        account.ConfirmEmail(now);
        if (recovery is not null)
        {
            account.StartTwoFactorSetup(new FakeSecretProtector().Protect(secret ?? Secret), now);
            account.EnableTwoFactor(0, [RecoveryCodes.Hash(recovery)], now);
        }

        more?.Invoke(account);
        db.Identities.Add(account);
        await db.SaveChangesAsync();
    }

    private async Task ChangeAsync(string email, Action<_Identity> change)
    {
        await using var db = database.NewContext();
        var account = await db.Identities.IgnoreQueryFilters().Include(i => i.RecoveryCodes).SingleAsync(i => i.Email == email);
        change(account);
        await db.SaveChangesAsync();
    }

    /// <summary>What an activation leaves in the row: a new activation time and a new secret (the setup is a separate earlier step).</summary>
    private Task ActivateAsync(string email, DateTime? at = null) => ChangeAsync(email, a =>
    {
        a.StartTwoFactorSetup(new FakeSecretProtector().Protect(Secret), DateTime.UtcNow);
        a.EnableTwoFactor(0, [RecoveryCodes.Hash(RecoveryCodes.Generate().First())], at ?? DateTime.UtcNow);
    });

    private async Task<Guid> IdOfAsync(string email)
    {
        await using var db = database.NewContext();
        return await db.Identities.IgnoreQueryFilters().Where(i => i.Email == email).Select(i => i.Id).SingleAsync();
    }

    private async Task<DateTime?> EnabledAtAsync(string email)
    {
        await using var db = database.NewContext();
        return await db.Identities.IgnoreQueryFilters().Where(i => i.Email == email).Select(i => i.TwoFactorEnabledAt).SingleAsync();
    }

    private SignInSet NewSet(Way way, params IInterceptor[] interceptors) =>
        new(database.ConnectionString, signUpEnabled: way == Way.SignUp, interceptors: interceptors);

    /// <summary>The state before the sign-in: the account (none for a new address) and, for the code ways, the mailed code.</summary>
    private async Task<Func<Task<SignInOutcome>>> PrepareAsync(Way way, string email, SignInSet set, Action<_Identity>? more = null)
    {
        if (way != Way.SignUp) await SeedAsync(email, more: more);
        if (way == Way.Password) return () => set.Password.HandleAsync(new SignIn(email, "password"), default);
        var code = (await set.MailedCodeAsync(email))!;
        return way == Way.Code
            ? () => set.SignInCode.HandleAsync(new SignInWithEmailCode(email, code), default)
            : () => set.SignInCode.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms, "en"), default);
    }

    private static Type Refusal(Way way) => way == Way.Password ? typeof(AccountChangedException) : typeof(InvalidSignInCodeException);

    private static async Task AssertRefusedAsync(Way way, Func<Task<SignInOutcome>> signIn) =>
        await Assert.ThrowsAsync(Refusal(way), signIn);

    private async Task AssertNothingStartedAsync(SignInSet set, string email)
    {
        var id = await IdOfAsync(email);
        await using var db = database.NewContext();
        Assert.Equal(0, await db.UserSessions.CountAsync(s => s.UserId == id));
        Assert.Equal(0, await db.RefreshTokens.CountAsync(t => t.UserId == id));
        Assert.Equal(0, await db.KnownBrowsers.CountAsync(b => b.UserId == id));
        Assert.Null(set.Cookies.Cookie);
        Assert.Null(set.Cookies.RefreshToken);
        Assert.Null(set.Cookies.BrowserId);
        Assert.Equal(0, set.Cookies.RefreshSets);
        Assert.Equal(0, set.Cookies.BrowserIdSets);
        Assert.Empty(set.Authenticator.Issued);
    }

    private async Task AssertOneSessionAsync(SignInSet set, string email)
    {
        var id = await IdOfAsync(email);
        await using var db = database.NewContext();
        Assert.Equal(1, await db.UserSessions.CountAsync(s => s.UserId == id && s.RevokedAt == null));
        Assert.Equal(1, await db.RefreshTokens.CountAsync(t => t.UserId == id));
        Assert.NotNull(set.Cookies.RefreshToken);
        Assert.Single(set.Authenticator.Issued);
    }

    /// <summary>One ordinary new sign-in of the account with two-step verification on asks for the second step.</summary>
    private async Task AssertNextSignInAsksForSecondStepAsync(string email)
    {
        await using var next = NewSet(Way.Password);
        var outcome = await next.Password.HandleAsync(new SignIn(email, "password"), default);
        Assert.Null(outcome.User);
        Assert.Equal(SignInStepDto.TwoFactorRequired, outcome.Step!.Code);
        Assert.NotNull(outcome.Step.Challenge);
    }

    // ---- R1 to R3: the activation commits at a fixed point ----

    [PostgresTheory]
    [MemberData(nameof(Ways))]
    public async Task R1_activation_before_the_decision_requires_the_second_step(Way way)
    {
        var email = Email();
        var point = new Point("K0", way == Way.SignUp, 2);
        point.Change = () => ActivateAsync(email);
        await using var set = NewSet(way, point.Interceptors);
        var signIn = await PrepareAsync(way, email, set);

        point.Arm();
        var outcome = await signIn();

        Assert.Equal(1, point.Fired);
        Assert.Null(outcome.User);
        Assert.Equal(SignInStepDto.TwoFactorRequired, outcome.Step!.Code);
        Assert.NotNull(outcome.Step.Challenge);
        await AssertNothingStartedAsync(set, email);
    }

    [PostgresTheory]
    [MemberData(nameof(Ways))]
    public async Task R2_activation_after_the_decision_refuses_the_session(Way way) => await RefusedAtAsync(way, "K1");

    [PostgresTheory]
    [MemberData(nameof(Ways))]
    public async Task R3_activation_before_the_session_transaction_refuses_the_session(Way way) => await RefusedAtAsync(way, "K2");

    private async Task RefusedAtAsync(Way way, string at)
    {
        var email = Email();
        var point = new Point(at, way == Way.SignUp, 2);
        point.Change = () => ActivateAsync(email);
        await using var set = NewSet(way, point.Interceptors);
        var signIn = await PrepareAsync(way, email, set);

        point.Arm();
        await AssertRefusedAsync(way, signIn);

        Assert.Equal(1, point.Fired);
        await AssertNothingStartedAsync(set, email);
        Assert.NotNull(await EnabledAtAsync(email));
        await AssertNextSignInAsksForSecondStepAsync(email);
    }

    // ---- R4, R5: the activation is committing ----

    private async Task<(PostgresRequest Request, EnableTwoFactorHandler Handler, string Code)> EnablingRequestAsync(string email)
    {
        // The setup is its own earlier step: a pending secret on the account.
        await ChangeAsync(email, a => a.StartTwoFactorSetup(new FakeSecretProtector().Protect(Secret), DateTime.UtcNow));
        var request = database.NewRequest();
        var handler = new EnableTwoFactorHandler(request.Actions, new FakeSecretProtector(), Options.Create(new TwoFactorConfiguration()));
        return (request, handler, Totp.CodeAt(Secret, DateTime.UtcNow));
    }

    [PostgresTheory]
    [MemberData(nameof(Ways))]
    public async Task R4_a_session_that_waits_for_a_committing_activation_is_refused(Way way)
    {
        var email = Email();
        PostgresRequest? enabler = null;
        Task? enabling = null;
        Action? release = null;
        var point = new Point("K0", way == Way.SignUp, 2);
        point.Change = async () =>
        {
            // Held at its commit: its row change is not visible yet, so the sign-in reads the state "off".
            if (way == Way.SignUp) await ChangeAsync(email, _ => { });
            var (request, handler, code) = await EnablingRequestAsync(email);
            enabler = request;
            release = request.Gate.Hold();
            enabling = handler.HandleAsync(new EnableTwoFactor(await IdOfAsync(email), code), default);
            await request.Gate.Reached.WaitAsync(TimeSpan.FromSeconds(30));
        };
        await using var set = NewSet(way, point.Interceptors);
        var signIn = await PrepareAsync(way, email, set);

        point.Arm();
        var running = Task.Run(signIn);
        await database.WaitUntilBlockedAsync();
        Assert.False(running.IsCompleted, "the session waits for the activation that holds the account row");
        release!();
        await enabling!;

        await Assert.ThrowsAsync(Refusal(way), () => running);
        Assert.Equal(1, point.Fired);
        await AssertNothingStartedAsync(set, email);
        Assert.NotNull(await EnabledAtAsync(email));
        await AssertNextSignInAsksForSecondStepAsync(email);
        await enabler!.DisposeAsync();
    }

    [PostgresTheory]
    [MemberData(nameof(Ways))]
    public async Task R5_an_activation_that_waits_for_a_committing_session_leaves_the_session_working(Way way)
    {
        var email = Email();
        var gate = new LockGate();
        // The setup is an earlier, separate step: it is written before the session takes its lock (a later write would wait for it).
        var point = new Point("K0", way == Way.SignUp, 2);
        point.Change = () => ChangeAsync(email, a => a.StartTwoFactorSetup(new FakeSecretProtector().Protect(Secret), DateTime.UtcNow));
        await using var set = NewSet(way, [.. point.Interceptors, .. gate.Interceptors]);
        var signIn = await PrepareAsync(way, email, set);

        point.Arm();
        var running = Task.Run(signIn);
        await gate.Gate.Reached.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(running.IsCompleted);
        var request = database.NewRequest();
        var handler = new EnableTwoFactorHandler(request.Actions, new FakeSecretProtector(), Options.Create(new TwoFactorConfiguration()));
        var code = Totp.CodeAt(Secret, DateTime.UtcNow);
        var enabling = Task.Run(async () => await handler.HandleAsync(new EnableTwoFactor(await IdOfAsync(email), code), default));
        await database.WaitUntilBlockedAsync();
        Assert.False(enabling.IsCompleted, "the activation waits for the session transaction that holds the account row");
        Assert.Equal(1, gate.Armed);
        gate.Release!();

        var outcome = await running;
        await enabling;
        Assert.NotNull(outcome.User);
        await AssertOneSessionAsync(set, email);
        // The session survives the activation, like any existing session, and renews.
        await using var renewal = database.NewRequest(set.Cookies.RefreshToken);
        Assert.NotNull(await renewal.Sessions.RenewAsync(default));
        Assert.NotNull(await EnabledAtAsync(email));
        await AssertNextSignInAsksForSecondStepAsync(email);
        await request.DisposeAsync();
    }

    // ---- C1 to C4: positive controls ----

    [PostgresTheory]
    [MemberData(nameof(Ways))]
    public async Task C1_with_the_two_step_state_off_and_unchanged_one_session_starts(Way way)
    {
        var email = Email();
        await using var set = NewSet(way);
        var signIn = await PrepareAsync(way, email, set);

        var outcome = await signIn();

        Assert.NotNull(outcome.User);
        await AssertOneSessionAsync(set, email);
    }

    [PostgresTheory]
    [InlineData(Way.Password, false)]
    [InlineData(Way.Password, true)]
    [InlineData(Way.Code, false)]
    [InlineData(Way.Code, true)]
    public async Task C2_with_the_two_step_state_on_and_unchanged_a_valid_second_step_starts_one_session(Way way, bool recoveryCode)
    {
        var email = Email();
        var recovery = RecoveryCodes.Generate().First();
        await using var set = NewSet(way);
        var signIn = await PrepareAsync(way, email, set, a =>
        {
            a.StartTwoFactorSetup(new FakeSecretProtector().Protect(Secret), DateTime.UtcNow);
            a.EnableTwoFactor(0, [RecoveryCodes.Hash(recovery)], DateTime.UtcNow);
        });

        var first = await signIn();
        Assert.Equal(SignInStepDto.TwoFactorRequired, first.Step!.Code);
        await AssertNothingStartedAsync(set, email);
        var outcome = await set.Second.HandleAsync(new SignInTwoFactor(first.Step.Challenge!,
            recoveryCode ? null : Totp.CodeAt(Secret, DateTime.UtcNow), recoveryCode ? recovery : null), default);

        Assert.NotNull(outcome.User);
        await AssertOneSessionAsync(set, email);
    }

    [PostgresFact]
    public async Task C3_google_is_not_compared_and_keeps_its_session_when_the_activation_commits_late()
    {
        var email = Email();
        await SeedAsync(email);
        var point = new Point("K2", false, 1);
        point.Change = () => ActivateAsync(email);
        await using var set = NewSet(Way.Password, point.Interceptors);
        var user = (await set.Accounts.GetForSignInAsync(email, default))!;

        point.Arm();
        var outcome = await set.Flow.ContinueAsync(user, false, SessionMethod.Google, skipTwoFactor: true, default);

        Assert.Equal(1, point.Fired);
        Assert.NotNull(outcome.User);
        await AssertOneSessionAsync(set, email);
    }

    [PostgresTheory]
    [InlineData("deactivated", false)]
    [InlineData("self-deleted", false)]
    [InlineData("deactivated", true)]
    public async Task C4_reactivation_with_an_unchanged_two_step_state_activates_the_account_and_starts_one_session(string state, bool twoFactor)
    {
        var email = Email();
        var recovery = RecoveryCodes.Generate().First();
        await SeedAsync(email, twoFactor ? recovery : null, more: a =>
        {
            if (state == "deactivated") a.Deactivate(DateTime.UtcNow); else a.DeleteBySelf(DateTime.UtcNow);
        });
        await using var set = NewSet(Way.Password);

        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);
        if (twoFactor)
        {
            Assert.Equal(SignInStepDto.TwoFactorRequired, first.Step!.Code);
            first = await set.Second.HandleAsync(new SignInTwoFactor(first.Step.Challenge!, null, recovery), default);
        }

        Assert.NotNull(first.Step!.Reactivation);
        var user = await set.Reactivate.HandleAsync(new ReactivateAccount(first.Step.Reactivation!), default);

        Assert.NotNull(user);
        await AssertOneSessionAsync(set, email);
        await using var db = database.NewContext();
        var account = await db.Identities.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Email == email);
        Assert.False(account.IsDeactivated);
        Assert.False(account.IsDeletedBySelf);
    }

    // ---- V1 to V3: the version is compared ----

    [PostgresFact]
    public async Task V1_switched_off_and_on_again_after_a_valid_second_step_refuses_the_session()
    {
        var email = Email();
        var recovery = RecoveryCodes.Generate().First();
        var point = new Point("K2", false, 1);
        point.Change = async () =>
        {
            await ChangeAsync(email, a => a.DisableTwoFactor());
            await ActivateAsync(email, DateTime.UtcNow.AddMinutes(1));
        };
        await using var set = NewSet(Way.Password, point.Interceptors);
        await SeedAsync(email, recovery);
        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);
        var before = await EnabledAtAsync(email);

        point.Arm();
        await Assert.ThrowsAsync<AccountChangedException>(() =>
            set.Second.HandleAsync(new SignInTwoFactor(first.Step!.Challenge!, null, recovery), default));

        Assert.Equal(1, point.Fired);
        Assert.NotEqual(before, await EnabledAtAsync(email));
        await AssertNothingStartedAsync(set, email);
    }

    [PostgresFact]
    public async Task V2_a_reactivation_ticket_from_before_the_activation_is_expired_and_the_account_stays_deactivated()
    {
        var email = Email();
        await SeedAsync(email, more: a => a.Deactivate(DateTime.UtcNow));
        await using var set = NewSet(Way.Password);
        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);
        await ActivateAsync(email);

        await Assert.ThrowsAsync<ReactivationExpiredException>(() =>
            set.Reactivate.HandleAsync(new ReactivateAccount(first.Step!.Reactivation!), default));

        await AssertNothingStartedAsync(set, email);
        await using var db = database.NewContext();
        Assert.True((await db.Identities.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Email == email)).IsDeactivated);
    }

    [PostgresFact]
    public async Task V3_an_activation_between_the_reactivation_and_the_session_leaves_the_account_active_without_a_session()
    {
        var email = Email();
        var point = new Point("K2", false, 1);
        point.Change = () => ActivateAsync(email);
        await using var set = NewSet(Way.Password, point.Interceptors);
        await SeedAsync(email, more: a => a.Deactivate(DateTime.UtcNow));
        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);

        point.Arm();
        await Assert.ThrowsAsync<AccountChangedException>(() =>
            set.Reactivate.HandleAsync(new ReactivateAccount(first.Step!.Reactivation!), default));

        Assert.Equal(1, point.Fired);
        await AssertNothingStartedAsync(set, email);
        await using var db = database.NewContext();
        Assert.False((await db.Identities.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Email == email)).IsDeactivated);
    }

    // ---- E1, E2: existing sessions are not touched ----

    private async Task<(Guid UserId, string Email, TestDevice A, TestDevice B)> TwoDevicesAsync()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await using var db = database.NewContext();
        await db.Identities.Where(i => i.Id == userId).ExecuteUpdateAsync(i => i.SetProperty(x => x.Password, "hashed:password"));
        var email = await db.Identities.Where(i => i.Id == userId).Select(i => i.Email).SingleAsync();
        return (userId, email, a, b);
    }

    [PostgresFact]
    public async Task E1_switching_two_step_verification_on_and_off_ends_no_session_and_renews_no_stamp()
    {
        var (userId, email, a, b) = await TwoDevicesAsync();
        var stamp = await database.StampAsync(userId);
        await ChangeAsync(email, x => x.StartTwoFactorSetup(new FakeSecretProtector().Protect(Secret), DateTime.UtcNow));
        await using var request = database.NewRequest();
        var codes = await new EnableTwoFactorHandler(request.Actions, new FakeSecretProtector(), Options.Create(new TwoFactorConfiguration()))
            .HandleAsync(new EnableTwoFactor(userId, Totp.CodeAt(Secret, DateTime.UtcNow)), default);
        await using var off = database.NewRequest();
        await new DisableTwoFactorHandler(off.Actions, new TwoFactorCodes(new FakeSecretProtector(), TimeProvider.System))
            .HandleAsync(new DisableTwoFactor(userId, "password", codes.RecoveryCodes[0]), default);

        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.DoesNotContain(request.Publisher.Published.Concat(off.Publisher.Published), m => m is UserAccessChanged);
        Assert.False(await database.SessionRevokedAsync(a.SessionId));
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
        await using var renewA = database.NewRequest(a.RawToken);
        await using var renewB = database.NewRequest(b.RawToken);
        Assert.NotNull(await renewA.Sessions.RenewAsync(default));
        Assert.NotNull(await renewB.Sessions.RenewAsync(default));
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task E2_a_renewal_that_starts_while_the_activation_is_committing_waits_and_succeeds(bool withinGrace)
    {
        var (userId, email, a, _) = await TwoDevicesAsync();
        var token = a.RawToken;
        if (withinGrace)
        {
            // The first renewal replaced the token; the old one is still accepted for a short time (reuse grace).
            await using var first = database.NewRequest(token);
            Assert.NotNull(await first.Sessions.RenewAsync(default));
        }

        var (enabler, handler, code) = await EnablingRequestAsync(email);
        var release = enabler.Gate.Hold();
        var enabling = handler.HandleAsync(new EnableTwoFactor(userId, code), default);
        await enabler.Gate.Reached.WaitAsync(TimeSpan.FromSeconds(30));
        await using var renewing = database.NewRequest(token);
        var renewal = Task.Run(() => renewing.Sessions.RenewAsync(default));
        await database.WaitUntilBlockedAsync();
        Assert.False(renewal.IsCompleted, "the renewal waits for the activation that holds the account row");
        release();
        await enabling;

        Assert.NotNull(await renewal);
        Assert.NotNull(await EnabledAtAsync(email));
        Assert.False(await database.SessionRevokedAsync(a.SessionId));
        await enabler.DisposeAsync();
    }
}
