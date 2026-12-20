using Identity.Application.Account;
using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.DAL.Repositories;
using Mailer.Contracts;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shared.Core.Exceptions;

namespace MyApp.Identity.Tests.Unit;

/// <summary>What a sign-in sends to the database, in order (SQL text only, no parameter values), and what it did with the transactions.</summary>
internal sealed class SqlRecorder : DbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly List<string> _entries = [];
    private readonly object _lock = new();

    public int Verifications { get; private set; }

    public string[] Take()
    {
        lock (_lock)
        {
            var copy = _entries.ToArray();
            _entries.Clear();
            return copy;
        }
    }

    public void Clear()
    {
        lock (_lock) _entries.Clear();
    }

    private void Add(string text)
    {
        lock (_lock)
        {
            _entries.Add(text);
            // One statement registers one code guess (the counted verification of a code).
            if (text.StartsWith("UPDATE \"SignInCodes\" AS c SET \"Attempts\"", StringComparison.Ordinal)
                || text.StartsWith("WITH account AS (", StringComparison.Ordinal)) Verifications++;
        }
    }

    private static string Normalize(string sql) => Regex.Replace(sql, @"\s+", " ").Trim();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Add(Normalize(command.CommandText));
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Add(Normalize(command.CommandText));
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Add(Normalize(command.CommandText));
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
        TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        Add("BEGIN");
        return ValueTask.FromResult(result);
    }

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Add("COMMIT");
        return Task.CompletedTask;
    }

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Add("ROLLBACK");
        return Task.CompletedTask;
    }
}

/// <summary>
/// The sign-in services of one process on a real PostgreSQL (the services of one replica). Password check, code check, second step
/// and reactivation use the repositories of the service; passwords and the clock are fakes unless given.
/// </summary>
internal sealed class SignInSet : IAsyncDisposable
{
    /// <summary>Keys for the sets made on this async flow (a counting or a real key ring); the fake keys when unset.</summary>
    public static readonly AsyncLocal<ISignInCodeKeys?> Keys = new();

    public SignInSet(string connectionString, bool signUpEnabled, IPasswordManager? passwords = null, TimeProvider? clock = null,
        params IInterceptor[] interceptors)
    {
        Db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString)
            .AddInterceptors(interceptors).Options);
        Features = new SignInCodeConfiguration { SignUpEnabled = signUpEnabled };
        Passwords = passwords ?? new FakePasswordManager();
        var time = clock ?? TimeProvider.System;
        var unit = new UnitOfWork(Db);
        var tickets = new PostgresSignUpTicketRepository(Db);
        var counters = new PostgresSignUpCounterRepository(Db);
        Accounts = new PostgresAccountRepository(Db);
        var users = new PostgresUserIdentityRepository(Db);
        Requests = new PostgresEmailSignInCodeRepository(Db);
        var browsers = new PostgresKnownBrowserRepository(Db);
        var sessionRepository = new PostgresUserSessionRepository(Db, browsers, NullLogger<PostgresUserSessionRepository>.Instance);
        var client = new FakeRequestClient { IpAddress = "10.9.9.9" };
        var sessions = new SessionService(new PostgresRefreshTokenRepository(Db), sessionRepository,
            new NewSignInAlert(Publisher, Options.Create(new AccountLinksConfiguration())), client, users, Authenticator,
            Cookies, time, Options.Create(new RefreshTokenConfiguration()), NullLogger<SessionService>.Instance);
        Tickets = new FakeSignInTickets(time);
        var flow = new SignInFlow(sessions, Tickets, users, time, Options.Create(new TwoFactorConfiguration()),
            Options.Create(new AdministrationConfiguration()));
        Flow = flow;
        var throttle = Throttle = new SignInThrottle(new PostgresSignInAttemptRepository(Db), time,
            Options.Create(new SignInThrottlingConfiguration()), new KnownBrowserScope(Cookies, browsers, time));
        var keys = Keys.Value ?? new FakeSignInCodeKeys();
        var options = Options.Create(Features);
        var limits = Options.Create(new SignUpLimitsConfiguration
        {
            PerIpPerDay = 1_000_000, GlobalPerDay = 1_000_000, ActivationsPerIpPerDay = 1_000_000, ActivationsGlobalPerDay = 1_000_000,
        });
        var secrets = new SignUpTicketSecrets(tickets, keys, time, limits);
        var signUp = new MailboxSignUp(tickets, counters, Accounts, users, new PostgresRoleRepository(Db), sessionRepository, Requests,
            Publisher, unit, Passwords, time, limits, Options.Create(new TermsConfiguration()));
        var codes = new EmailSignInCodes(Requests, keys, time, options);
        Request = new RequestEmailCodeHandler(throttle, Publisher, unit, Requests, counters, client, new FakeRequestLanguage(), time,
            options, limits);
        Worker = new SignInCodeEmails(Accounts, Requests, Publisher, tickets, counters, unit, options, limits, time,
            NullLogger<SignInCodeEmails>.Instance);
        Issue = new IssueSignInCodeHandler(Accounts, Requests, codes, secrets, tickets, unit, options, time);
        SignInCode = new SignInWithEmailCodeHandler(flow, throttle, codes, Accounts, new SignInCodeCheck(tickets, keys, time, options, limits), signUp, client, time, options,
            Options.Create(new TermsConfiguration()));
        Password = new SignInHandler(flow, throttle, Passwords, Accounts, users, time);
        TwoFactor = new TwoFactorCodes(new FakeSecretProtector(), time);
        Second = new SignInTwoFactorHandler(Tickets, Accounts, TwoFactor, throttle, flow,
            unit, time);
        var actions = Actions = new AccountActions(Accounts, sessionRepository, sessions, throttle, Passwords, Publisher, unit, time,
            Options.Create(new AccountLinksConfiguration()));
        Reactivate = new ReactivateAccountHandler(Tickets, Accounts, actions, flow);
    }

    public IdentityDbContext Db { get; }
    public SignInThrottle Throttle { get; }
    public TwoFactorCodes TwoFactor { get; }
    public AccountActions Actions { get; }
    public SignInCodeConfiguration Features { get; }
    public IPasswordManager Passwords { get; }
    public FakeHttpContextTokenService Cookies { get; } = new();
    public FakeAuthenticator Authenticator { get; } = new();
    public FakeMessagePublisher Publisher { get; } = new();
    public FakeSignInTickets Tickets { get; }
    public SignInFlow Flow { get; }
    public PostgresAccountRepository Accounts { get; }
    public PostgresEmailSignInCodeRepository Requests { get; }
    public RequestEmailCodeHandler Request { get; }
    public SignInCodeEmails Worker { get; }
    public IssueSignInCodeHandler Issue { get; }
    public SignInWithEmailCodeHandler SignInCode { get; }
    public SignInHandler Password { get; }
    public SignInTwoFactorHandler Second { get; }
    public ReactivateAccountHandler Reactivate { get; }

    /// <summary>Asks for a code for the address as the browser would and lets the worker and Mailer's request run.</summary>
    public async Task<string?> MailedCodeAsync(string email)
    {
        await Request.HandleAsync(new RequestEmailCode(email), default);
        var message = Publisher.Published.OfType<SendSignInCode>().Last(m => m.Email == email);
        if (await Worker.SendAsync(message, default) != SignInCodeEmailOutcome.Sent) return null;
        var notice = Publisher.Published.OfType<AccountNoticeEmail>().Last(n => n.Email == email);
        return (await Issue.HandleAsync(new IssueSignInCode(notice.UserId ?? Guid.Empty, message.Id), default))?.Code;
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}

/// <summary>
/// Correction of the sign-in queries and of the loading of permissions (KON-01 4d, plan sections 2 to 5): the modules a user is
/// denied reach the token and the answer on every way in; a change between the credential check and the session refuses the
/// session; a failed check sends the same statements whatever the account is; parallel wrong guesses on two sets of services use
/// exactly the allowed checks. Synthetic data on the local PostgreSQL; skipped without it.
/// </summary>
public sealed class SignInCorrectionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string Module = "photodrop";
    private static readonly string[] States =
        ["absent", "confirmed", "confirmed-modules", "blocked", "deactivated", "self-deleted"];

    private static string Email() => $"kon-{Guid.NewGuid():N}@example.com";

    private async Task<Guid> RoleIdAsync()
    {
        await using var db = database.NewContext();
        return (await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User")).Id;
    }

    private async Task<Guid?> SeedAsync(string email, string state, Action<_Identity>? more = null)
    {
        if (state.StartsWith("absent", StringComparison.Ordinal)) return null;
        var now = DateTime.UtcNow;
        await using var db = database.NewContext();
        var account = new _Identity(email, "hashed:password", await RoleIdAsync(), "1", now);
        if (!state.StartsWith("unconfirmed", StringComparison.Ordinal)) account.ConfirmEmail(now);
        switch (state)
        {
            case "confirmed-modules": account.SetDeniedModules([Module], now); break;
            case "blocked": account.Block(null, "synthetic", false, Guid.NewGuid(), now); break;
            case "deactivated": account.Deactivate(now); break;
            case "self-deleted": account.DeleteBySelf(now); break;
        }

        more?.Invoke(account);
        db.Identities.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private SignInSet NewSet(bool enabled = false, IPasswordManager? passwords = null, TimeProvider? clock = null,
        params IInterceptor[] interceptors) =>
        new(database.ConnectionString, enabled, passwords, clock, interceptors);

    private async Task AssertNoSessionAsync(SignInSet set, Guid id)
    {
        await using var db = database.NewContext();
        Assert.Equal(0, await db.UserSessions.CountAsync(s => s.UserId == id));
        Assert.Equal(0, await db.RefreshTokens.CountAsync(t => t.UserId == id));
        Assert.Null(set.Cookies.Cookie);
        Assert.Null(set.Cookies.RefreshToken);
        Assert.Empty(set.Authenticator.Issued);
    }

    // ---- P1 / P3: permissions on every way in ----

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task P1_password_sign_in_carries_the_denied_modules(bool denied)
    {
        var email = Email();
        await SeedAsync(email, denied ? "confirmed-modules" : "confirmed");
        await using var set = NewSet();

        var outcome = await set.Password.HandleAsync(new SignIn(email, "password"), default);

        Assert.Equal(denied ? [Module] : [], Assert.Single(set.Authenticator.DeniedModules));
        Assert.Equal(denied ? [Module] : [], outcome.User!.DeniedModules.OrderBy(m => m));
    }

    [PostgresFact]
    public async Task P1_e_mail_code_sign_in_carries_the_denied_modules()
    {
        var email = Email();
        await SeedAsync(email, "confirmed-modules");
        await using var set = NewSet();
        var code = await set.MailedCodeAsync(email);

        var outcome = await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, code!), default);

        Assert.Equal([Module], Assert.Single(set.Authenticator.DeniedModules));
        Assert.Equal([Module], outcome.User!.DeniedModules.OrderBy(m => m));
    }

    [PostgresFact]
    public async Task P1_second_step_with_a_recovery_code_carries_the_denied_modules()
    {
        var email = Email();
        var recovery = RecoveryCodes.Generate().First();
        await SeedAsync(email, "confirmed-modules", a =>
        {
            a.StartTwoFactorSetup(new FakeSecretProtector().Protect("SECRET"), DateTime.UtcNow);
            a.EnableTwoFactor(0, [RecoveryCodes.Hash(recovery)], DateTime.UtcNow);
        });
        await using var set = NewSet();

        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);
        Assert.Equal(SignInStepDto.TwoFactorRequired, first.Step!.Code);
        Assert.Empty(set.Authenticator.Issued);
        var outcome = await set.Second.HandleAsync(new SignInTwoFactor(first.Step.Challenge!, null, recovery), default);

        Assert.Equal([Module], Assert.Single(set.Authenticator.DeniedModules));
        Assert.Equal([Module], outcome.User!.DeniedModules.OrderBy(m => m));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task P1_google_sign_in_carries_the_denied_modules(bool denied)
    {
        var email = Email();
        var subject = $"g-{Guid.NewGuid():N}";
        await SeedAsync(email, denied ? "confirmed-modules" : "confirmed", a => a.LinkGoogle(subject, email));
        await using var set = NewSet();
        var google = new GoogleAccountSignIn(new PostgresGoogleAccountRepository(set.Db), new PostgresUserIdentityRepository(set.Db),
            new PostgresRoleRepository(set.Db), new PostgresGoogleLinkRepository(set.Db), set.Passwords, new FakeRequestLanguage(), Options.Create(new TermsConfiguration()),
            set.Flow, TimeProvider.System);

        var result = await google.CompleteAsync(new GoogleProfile(subject, email), null, false, default);

        Assert.True(result.Success);
        Assert.Equal(denied ? [Module] : [], Assert.Single(set.Authenticator.DeniedModules));
    }

    [PostgresFact]
    public async Task P1_second_step_with_an_authenticator_code_carries_the_denied_modules()
    {
        var email = Email();
        var secret = Totp.NewSecret();
        await SeedAsync(email, "confirmed-modules", a =>
        {
            a.StartTwoFactorSetup(new FakeSecretProtector().Protect(secret), DateTime.UtcNow);
            a.EnableTwoFactor(0, [RecoveryCodes.Hash(RecoveryCodes.Generate().First())], DateTime.UtcNow);
        });
        await using var set = NewSet();

        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);
        Assert.Equal(SignInStepDto.TwoFactorRequired, first.Step!.Code);
        Assert.Empty(set.Authenticator.Issued);
        var outcome = await set.Second.HandleAsync(
            new SignInTwoFactor(first.Step.Challenge!, Totp.CodeAt(secret, DateTime.UtcNow), null), default);

        Assert.Equal([Module], Assert.Single(set.Authenticator.DeniedModules));
        Assert.Equal([Module], outcome.User!.DeniedModules.OrderBy(m => m));
    }

    [PostgresTheory]
    [InlineData("deactivated")]
    [InlineData("self-deleted")]
    public async Task P1_reactivation_carries_the_denied_modules(string state)
    {
        var email = Email();
        await SeedAsync(email, state, a => a.SetDeniedModules([Module], DateTime.UtcNow));
        await using var set = NewSet();

        var first = await set.Password.HandleAsync(new SignIn(email, "password"), default);
        Assert.Null(first.User);
        var user = await set.Reactivate.HandleAsync(new ReactivateAccount(first.Step!.Reactivation!), default);

        Assert.Equal([Module], Assert.Single(set.Authenticator.DeniedModules));
        Assert.Equal([Module], user.DeniedModules.OrderBy(m => m));
    }

    // ---- P2: a change between the check and the session ----

    /// <summary>Runs one change on a separate connection at a fixed point of the sign-in: before the second read of the account
    /// (between the credential check and the reload) or at the start of the session transaction (after the reload).</summary>
    private sealed class Hook(bool beforeReload, Func<Task> change)
    {
        private int _reads;
        public int Fired { get; private set; }

        /// <summary>Counts the reads of the account from here on (the preparation of the test is not part of the sign-in).</summary>
        public void Arm()
        {
            _reads = 0;
            _armed = true;
        }

        private bool _armed;

        public IInterceptor[] Interceptors => [new Commands(this), new Transactions(this)];

        private sealed class Commands(Hook hook) : DbCommandInterceptor
        {
            public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
                CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
                    && command.CommandText.Contains("FROM \"Identities\"", StringComparison.Ordinal)
                    && !command.CommandText.Contains("FOR SHARE", StringComparison.Ordinal)
                    && hook._armed && ++hook._reads == 2 && hook is { Fired: 0, _beforeReload: true })
                {
                    await hook.RunAsync();
                }

                return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }
        }

        private sealed class Transactions(Hook hook) : DbTransactionInterceptor
        {
            public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
                TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
                CancellationToken cancellationToken = default)
            {
                if (hook is { _beforeReload: false, Fired: 0, _armed: true } && hook._reads >= 2) await hook.RunAsync();
                return await base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
            }
        }

        private readonly bool _beforeReload = beforeReload;

        private async Task RunAsync()
        {
            Fired++;
            await change();
        }
    }

    [PostgresTheory]
    [InlineData("password", true)]
    [InlineData("password", false)]
    [InlineData("code", true)]
    [InlineData("code", false)]
    public async Task P2_a_module_denied_after_the_check_refuses_the_session(string kind, bool beforeReload)
    {
        var email = Email();
        var id = (await SeedAsync(email, "confirmed"))!.Value;
        var hook = new Hook(beforeReload, async () =>
        {
            await using var db = database.NewContext();
            var account = await db.Identities.Include(i => i.DeniedModules).SingleAsync(i => i.Id == id);
            account.SetDeniedModules([Module], DateTime.UtcNow);
            await db.SaveChangesAsync();
        });
        await using var set = NewSet(interceptors: [.. hook.Interceptors]);
        string? code = null;
        if (kind == "code")
        {
            code = await set.MailedCodeAsync(email);
        }

        hook.Arm();
        var hookBefore = hook.Fired;
        Func<Task> signIn = kind == "password"
            ? () => set.Password.HandleAsync(new SignIn(email, "password"), default)
            : () => set.SignInCode.HandleAsync(new SignInWithEmailCode(email, code!), default);
        if (kind == "password") await Assert.ThrowsAsync<AccountChangedException>(signIn);
        else await Assert.ThrowsAsync<InvalidSignInCodeException>(signIn);

        Assert.Equal(1, hook.Fired - hookBefore);
        await AssertNoSessionAsync(set, id);
    }

    // ---- E1: the same statements for every account state ----

    private async Task<(string[][] Statements, string[] Outcomes)> AttemptsAsync(string kind, string state, bool cookie, bool enabled)
    {
        var email = Email();
        var start = DateTime.UtcNow;
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(
            new DateTimeOffset(start.Year, start.Month, start.Day, start.Hour, start.Minute, start.Second, TimeSpan.Zero));
        var seeded = state.Replace("-ticket", "").Replace("-active-code", "");
        var id = await SeedAsync(email, seeded);
        var recorder = new SqlRecorder();
        var statements = new List<string[]>();
        var outcomes = new List<string>();
        string? browser = cookie ? BrowserId.Create() : null;
        string wrongCode = new('9', EmailSignInCodes.Length);

        // A row that holds a code exists before the attempts (and only then): a confirmed account with an active code, or a ticket.
        var accountCode = kind == "code" && state.EndsWith("-active-code", StringComparison.Ordinal);
        var ticket = kind == "code" && state.EndsWith("-ticket", StringComparison.Ordinal);
        if (accountCode || ticket)
        {
            Assert.True(enabled || accountCode);
            await using var issuing = new SignInSet(database.ConnectionString, enabled, null, clock);
            Assert.NotNull(await issuing.MailedCodeAsync(email));
        }

        async Task<(int Accounts, int Tickets, int Attempts)> RowsAsync()
        {
            await using var db = database.NewContext();
            var codeRows = await db.Database.SqlQuery<int>($"""SELECT COALESCE(SUM("Attempts"), 0)::int AS "Value" FROM "SignInCodes" WHERE "UserId" = {id ?? Guid.Empty}""").SingleAsync();
            var codeCount = await db.Database.SqlQuery<int>($"""SELECT COUNT(*)::int AS "Value" FROM "SignInCodes" WHERE "UserId" = {id ?? Guid.Empty}""").SingleAsync();
            var ticketCount = await db.Database.SqlQuery<int>($"""SELECT COUNT(*)::int AS "Value" FROM "SignUpTickets" WHERE "Email" = {email}""").SingleAsync();
            var ticketAttempts = await db.Database.SqlQuery<int>($"""SELECT COALESCE(SUM("Attempts"), 0)::int AS "Value" FROM "SignUpTickets" WHERE "Email" = {email}""").SingleAsync();
            return (codeCount, ticketCount, codeRows + ticketAttempts);
        }

        var before = await RowsAsync();
        Assert.Equal(accountCode ? 1 : 0, before.Accounts);
        Assert.Equal(ticket ? 1 : 0, before.Tickets);
        Assert.Equal(0, before.Attempts);

        for (var attempt = 1; attempt <= 6; attempt++)
        {
            if (attempt == 6) clock.Advance(TimeSpan.FromSeconds(7));
            await using var set = new SignInSet(database.ConnectionString, enabled, null, clock, recorder);
            set.Cookies.BrowserId = browser;
            recorder.Clear();
            var issued = set.Authenticator.Issued.Count;
            try
            {
                if (kind == "password") await set.Password.HandleAsync(new SignIn(email, FakePasswordManager.WrongPassword), default);
                else await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, wrongCode), default);
                outcomes.Add("signed-in");
            }
            catch (TooManySignInAttemptsException e)
            {
                outcomes.Add($"TOO_MANY {Math.Round(e.RetryAfter!.Value.TotalSeconds)}");
            }
            catch (CustomException e)
            {
                outcomes.Add(e.Code);
            }

            statements.Add(recorder.Take());
            Assert.Equal(issued, set.Authenticator.Issued.Count);
        }

        var after = await RowsAsync();
        Assert.Equal(before.Accounts, after.Accounts);
        Assert.Equal(before.Tickets, after.Tickets);
        // The row that holds a code counted the five guesses that were checked; the sixth was refused before any code was read.
        Assert.Equal(accountCode || ticket ? 5 : 0, after.Attempts);
        return ([.. statements], [.. outcomes]);
    }

    public static TheoryData<string, bool> Kinds() => new()
    {
        { "password", false }, { "password", true }, { "code", false }, { "code", true },
    };

    private static void AssertOutcomes(string kind, string[] outcomes)
    {
        var wrong = kind == "password" ? "InvalidCredentials" : outcomes[0];
        Assert.Equal([wrong, wrong, wrong, wrong, "TOO_MANY 300", "TOO_MANY 293"], outcomes);
    }

    [PostgresTheory]
    [MemberData(nameof(Kinds))]
    public async Task E1_a_failed_check_sends_the_same_statements_for_every_account_state(string kind, bool cookie)
    {
        var baseline = await AttemptsAsync(kind, "absent", cookie, enabled: false);
        AssertOutcomes(kind, baseline.Outcomes);

        foreach (var state in States.Skip(1).Concat(kind == "code" ? ["confirmed-active-code"] : []))
        {
            var result = await AttemptsAsync(kind, state, cookie, enabled: false);
            for (var i = 0; i < 6; i++)
            {
                Assert.True(baseline.Statements[i].SequenceEqual(result.Statements[i]),
                    $"{kind}/{state}/cookie={cookie}: attempt {i + 1} differs from an absent account:\n"
                    + $"absent: {string.Join(" | ", baseline.Statements[i])}\n{state}: {string.Join(" | ", result.Statements[i])}");
            }

            Assert.Equal(baseline.Outcomes, result.Outcomes);
            Assert.DoesNotContain(result.Statements.SelectMany(s => s), s => s.Contains("UserDeniedModules", StringComparison.Ordinal));
        }

        // The sixth attempt is refused before any account is read: only the known-browser scope may touch "Identities" (a cookie).
        Assert.DoesNotContain(baseline.Statements[5], s => s.Contains("\"Identities\"", StringComparison.Ordinal)
            && !s.StartsWith("SELECT i.\"Id\" FROM \"Identities\"", StringComparison.Ordinal));
        Assert.DoesNotContain(baseline.Statements[5], s => s.Contains("\"SignInCodes\"", StringComparison.Ordinal)
            || s.Contains("\"Roles\"", StringComparison.Ordinal));
    }

    /// <summary>With the registration flag on every address, whatever its state, sends the same statements, as with the flag off
    /// (one combined statement for the code, one comparison). Strict: the statement lists are equal, not "almost".</summary>
    [PostgresTheory]
    [MemberData(nameof(Kinds))]
    public async Task E1_with_the_flag_on_every_state_sends_the_same_statements(string kind, bool cookie)
    {
        string[] states = ["absent", "confirmed", "confirmed-modules", "blocked", "deactivated", "self-deleted", "unconfirmed"];
        if (kind == "code") states = [.. states, "absent-ticket", "unconfirmed-ticket", "confirmed-active-code"];

        var baseline = await AttemptsAsync(kind, "absent", cookie, enabled: true);
        AssertOutcomes(kind, baseline.Outcomes);
        foreach (var state in states.Skip(1))
        {
            var result = await AttemptsAsync(kind, state, cookie, enabled: true);
            for (var i = 0; i < 6; i++)
            {
                Assert.True(baseline.Statements[i].SequenceEqual(result.Statements[i]),
                    $"{kind}/{state}/cookie={cookie}: attempt {i + 1} differs from an absent address:\n"
                    + $"absent: {string.Join(" | ", baseline.Statements[i])}\n{state}: {string.Join(" | ", result.Statements[i])}");
            }

            Assert.Equal(baseline.Outcomes, result.Outcomes);
        }

        if (kind == "code")
        {
            // Exactly one statement writes a guess per attempt, and it is the same text for every state.
            for (var i = 0; i < 5; i++)
            {
                Assert.Single(baseline.Statements[i], x => x.StartsWith("WITH account AS", StringComparison.Ordinal));
            }
        }
    }

    // ---- C1: parallel wrong guesses on two sets of services ----

    [PostgresTheory]
    [InlineData("password")]
    [InlineData("code")]
    public async Task C1_fifty_parallel_wrong_guesses_on_two_sets_use_exactly_the_allowed_checks(string kind)
    {
        var email = Email();
        var accountId = (await SeedAsync(email, "confirmed"))!.Value;
        if (kind == "code")
        {
            await using var issuing = NewSet();
            await issuing.MailedCodeAsync(email);
        }

        int reservationsBefore;
        await using (var probe = database.NewContext())
        {
            reservationsBefore = (await probe.SignInAttempts.AsNoTracking().ToListAsync()).Sum(r => r.Reservations.Length);
        }

        var verified = new int[2];
        var recorders = new[] { new SqlRecorder(), new SqlRecorder() };
        var barrier = new TaskCompletionSource();
        var wrong = new string('9', EmailSignInCodes.Length);
        var tasks = Enumerable.Range(0, 50).Select(n => Task.Run(async () =>
        {
            var side = n % 2;
            var passwords = new FakePasswordManager { OnVerify = () => Interlocked.Increment(ref verified[side]) };
            await using var set = NewSet(false, passwords, null, recorders[side]);
            await barrier.Task;
            try
            {
                if (kind == "password") await set.Password.HandleAsync(new SignIn(email, FakePasswordManager.WrongPassword), default);
                else await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, wrong), default);
                return "signed-in";
            }
            catch (TooManySignInAttemptsException)
            {
                return "locked";
            }
            catch (CustomException e)
            {
                return e.Code;
            }
        })).ToArray();
        barrier.SetResult();
        var answers = await Task.WhenAll(tasks);

        var checks = kind == "password" ? verified.Sum() : recorders.Sum(r => r.Verifications);
        Assert.Equal(5, checks);
        Assert.Equal(46, answers.Count(a => a == "locked"));
        Assert.Equal(4, answers.Count(a => a is not "locked" and not "signed-in"));
        Assert.DoesNotContain("signed-in", answers);
        await using var db = database.NewContext();
        var after = (await db.SignInAttempts.AsNoTracking().ToListAsync()).Sum(r => r.Reservations.Length);
        Console.WriteLine($"C1 {kind}: reservations in table = {after - reservationsBefore}");
        Assert.Equal(5, after - reservationsBefore);
        if (kind == "code")
        {
            Assert.Equal(5, await db.SignInCodes.AsNoTracking().Where(c => c.UserId == accountId).Select(c => c.Attempts).SingleAsync());
        }
    }
}
