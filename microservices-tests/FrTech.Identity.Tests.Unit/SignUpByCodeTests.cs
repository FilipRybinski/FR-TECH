using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.DAL.Repositories;
using Mailer.Contracts;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// Registration by a code for an address without an account (plan stage 8: § 1.1 to § 1.4, D18) on a real PostgreSQL: the request
/// path with its budgets, the worker that stores the ticket, the code made on Mailer's request, the check with its terms and the
/// transaction that creates the account. The switch is off by default and then nothing of it runs. Component checks with
/// synthetic data; skipped without the local PostgreSQL.
/// </summary>
public sealed class SignUpByCodeTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static string Email() => $"by-code-{Guid.NewGuid():N}@example.com";
    private static string Network() => $"10.{Random.Shared.Next(1, 250)}.{Random.Shared.Next(1, 250)}.{Random.Shared.Next(1, 250)}";
    private static readonly string CurrentTerms = new TermsConfiguration().CurrentVersion;

    private static SignUpLimitsConfiguration Unlimited => new()
    {
        PerIpPerDay = 1_000_000, GlobalPerDay = 1_000_000, ActivationsPerIpPerDay = 1_000_000, ActivationsGlobalPerDay = 1_000_000,
    };

    private static SignUpLimitsConfiguration Limited(Action<SignUpLimitsConfiguration> change)
    {
        var limits = Unlimited;
        change(limits);
        return limits;
    }

    private sealed class Rig : IAsyncDisposable
    {
        public Rig(PostgresDatabase database, bool enabled, SignUpLimitsConfiguration? limits = null, string? network = null,
            params IInterceptor[] interceptors)
        {
            Db = database.NewContext(interceptors);
            Features = new SignInCodeConfiguration { SignUpEnabled = enabled };
            Limits = limits ?? Unlimited;
            Network = network ?? SignUpByCodeTests.Network();
            var time = TimeProvider.System;
            var unit = new UnitOfWork(Db);
            var tickets = new PostgresSignUpTicketRepository(Db);
            var counters = new PostgresSignUpCounterRepository(Db);
            Accounts = new PostgresAccountRepository(Db);
            var users = new PostgresUserIdentityRepository(Db);
            Requests = new PostgresEmailSignInCodeRepository(Db);
            var browsers = new PostgresKnownBrowserRepository(Db);
            var sessionRepository = new PostgresUserSessionRepository(Db, browsers, NullLogger<PostgresUserSessionRepository>.Instance);
            var cookies = Cookies;
            var client = new FakeRequestClient { IpAddress = Network };
            var sessions = new SessionService(new PostgresRefreshTokenRepository(Db), sessionRepository,
                new NewSignInAlert(Publisher, Options.Create(new AccountLinksConfiguration())), client, users, Authenticator,
                cookies, time, Options.Create(new RefreshTokenConfiguration()), NullLogger<SessionService>.Instance);
            var flow = new SignInFlow(sessions, new FakeSignInTickets(time), users, time, Options.Create(new TwoFactorConfiguration()),
                Options.Create(new AdministrationConfiguration()));
            var throttle = new SignInThrottle(new PostgresSignInAttemptRepository(Db), time,
                Options.Create(new SignInThrottlingConfiguration()), new KnownBrowserScope(cookies, browsers, time));
            var keys = new FakeSignInCodeKeys();
            var options = Options.Create(Features);
            var limitOptions = Options.Create(Limits);
            Secrets = new SignUpTicketSecrets(tickets, keys, time, limitOptions);
            Tickets = tickets;
            var signUp = new MailboxSignUp(tickets, counters, Accounts, users, new PostgresRoleRepository(Db), sessionRepository, Requests,
                Publisher, unit, new FakePasswordManager(), time, limitOptions, Options.Create(new TermsConfiguration()));
            var codes = new EmailSignInCodes(Requests, keys, time, options);
            Request = new RequestEmailCodeHandler(throttle, Publisher, unit, Requests, counters, client, new FakeRequestLanguage(), time,
                options, limitOptions);
            Worker = new SignInCodeEmails(Accounts, Requests, Publisher, tickets, counters, unit, options, limitOptions, time,
                NullLogger<SignInCodeEmails>.Instance);
            Issue = new IssueSignInCodeHandler(Accounts, Requests, codes, Secrets, tickets, unit, options, time);
            SignIn = new SignInWithEmailCodeHandler(flow, throttle, codes, Accounts, new SignInCodeCheck(tickets, keys, time, options, limitOptions), signUp, client, time, options,
                Options.Create(new TermsConfiguration()));
        }

        public IdentityDbContext Db { get; }
        public FakeHttpContextTokenService Cookies { get; } = new();
        public FakeAuthenticator Authenticator { get; } = new();
        public SignInCodeConfiguration Features { get; }
        public SignUpLimitsConfiguration Limits { get; }
        public string Network { get; }
        public FakeMessagePublisher Publisher { get; } = new();
        public PostgresAccountRepository Accounts { get; }
        public PostgresEmailSignInCodeRepository Requests { get; }
        public PostgresSignUpTicketRepository Tickets { get; }
        public SignUpTicketSecrets Secrets { get; }
        public RequestEmailCodeHandler Request { get; }
        public SignInCodeEmails Worker { get; }
        public IssueSignInCodeHandler Issue { get; }
        public SignInWithEmailCodeHandler SignIn { get; }

        public IEnumerable<SendSignInCode> Sent => Publisher.Published.OfType<SendSignInCode>();

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    /// <summary>Asks for a code for the address and lets the worker and Mailer's request run; returns the code Mailer would mail.</summary>
    private static async Task<string?> MailedCodeAsync(Rig rig, string email, bool expectIssued = true)
    {
        await rig.Request.HandleAsync(new RequestEmailCode(email), default);
        var message = rig.Sent.Last(m => m.Email == email);
        var outcome = await rig.Worker.SendAsync(message, default);
        if (outcome != SignInCodeEmailOutcome.Sent) return null;

        var notice = rig.Publisher.Published.OfType<AccountNoticeEmail>().Last(n => n.Email == email);
        Assert.Equal(AccountNoticeKind.SignInCode, notice.Kind);
        Assert.Null(notice.UserId);
        var issued = await rig.Issue.HandleAsync(new IssueSignInCode(Guid.Empty, message.Id), default);
        Assert.Equal(expectIssued, issued is not null);
        Assert.True(issued is null || issued.Email == email);
        return issued?.Code;
    }

    private async Task<bool> HasAccountAsync(string email)
    {
        await using var db = database.NewContext();
        return await db.Identities.IgnoreQueryFilters().AnyAsync(i => i.Email == email);
    }

    private async Task<SignUpTicket?> TicketAsync(string email)
    {
        await using var db = database.NewContext();
        return await new PostgresSignUpTicketRepository(db).GetAsync(email, default);
    }

    /// <summary>
    /// Runs one change on a separate connection at a fixed point of the final sign-in, without sleeps or races: point A is the commit
    /// of the activation transaction (the one that consumes the ticket), point B the start of the next transaction after the second
    /// read of the account (the session). The change is awaited to its commit before the sign-in goes on.
    /// </summary>
    private sealed class SessionHook(bool beforeSession, Func<Task> change)
    {
        private bool _activation;
        private bool _committed;
        private bool _read;

        public bool BeforeSession => beforeSession;
        public int Fired { get; private set; }
        public List<string> Transactions { get; } = [];
        public IInterceptor[] Interceptors => [new Commands(this), new Transactions_(this)];

        private sealed class Commands(SessionHook hook) : DbCommandInterceptor
        {
            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
                CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                hook.Seen(command.CommandText);
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
                InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                hook.Seen(command.CommandText);
                return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
            }
        }

        private sealed class Transactions_(SessionHook hook) : DbTransactionInterceptor
        {
            public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
                CancellationToken cancellationToken = default)
            {
                await base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
                if (hook._activation && !hook._committed)
                {
                    hook._committed = true;
                    if (!hook.BeforeSession) await hook.RunAsync();
                }
            }

            public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
                TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
                CancellationToken cancellationToken = default)
            {
                if (hook.BeforeSession && hook._committed && hook._read && hook.Fired == 0) await hook.RunAsync();
                return await base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
            }
        }

        private void Seen(string sql)
        {
            if (sql.Contains("SET \"ConsumedAt\"", StringComparison.Ordinal)) _activation = true;
            else if (_committed && sql.Contains("FROM \"Identities\"", StringComparison.Ordinal)) _read = true;
        }

        private async Task RunAsync()
        {
            Fired++;
            await change();
        }
    }

    /// <summary>The state before the final sign-in: a code was mailed for an address with no account or with one unconfirmed row.</summary>
    private async Task<(string Email, string Code, Guid? OldId)> PrepareAsync(Rig rig, bool claimed)
    {
        var email = Email();
        Guid? oldId = null;
        if (claimed)
        {
            await using var seed = database.NewContext();
            var role = await seed.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
            var row = new _Identity(email, "hashed:someone-else", role.Id, "1", DateTime.UtcNow);
            seed.Identities.Add(row);
            await seed.SaveChangesAsync();
            oldId = row.Id;
        }

        return (email, (await MailedCodeAsync(rig, email))!, oldId);
    }

    /// <summary>Applies the change to the account of the address (as the activation left it) and returns its Id.</summary>
    private async Task<Guid> ChangeAccountAsync(string email, Action<_Identity> change)
    {
        await using var db = database.NewContext();
        var account = await db.Identities.IgnoreQueryFilters().Include(i => i.DeniedModules).SingleAsync(i => i.Email == email);
        change(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private async Task AssertNoSessionAsync(Rig rig, string email, Guid accountId)
    {
        await using var db = database.NewContext();
        Assert.Equal(0, await db.UserSessions.CountAsync(s => s.UserId == accountId));
        Assert.Equal(0, await db.RefreshTokens.CountAsync(t => t.UserId == accountId));
        Assert.Equal(0, await db.KnownBrowsers.CountAsync(b => b.UserId == accountId));
        Assert.Null(rig.Cookies.Cookie);
        Assert.Null(rig.Cookies.RefreshToken);
        Assert.Null(rig.Cookies.BrowserId);
        Assert.Equal(0, rig.Cookies.RefreshSets);
        Assert.Equal(0, rig.Cookies.BrowserIdSets);
        Assert.Empty(rig.Authenticator.Issued);
        Assert.NotNull((await TicketAsync(email))!.ConsumedAt);
    }

    public static TheoryData<string, bool> ChangesAfterTheActivation()
    {
        var data = new TheoryData<string, bool>();
        foreach (var claimed in new[] { false, true })
        {
            foreach (var change in new[] { "block", "password", "denied-module", "address", "ended-sessions" })
            {
                data.Add(change, claimed);
            }
        }

        return data;
    }

    private static Action<_Identity> Change(string name, DateTime now) => name switch
    {
        "block" => a => a.Block(null, null, true, Guid.NewGuid(), now),
        "password" => a => a.SetPassword("hashed:new-password", now),
        "denied-module" => a => a.SetDeniedModules(["photodrop"], now),
        "address" => a =>
        {
            a.RequestEmailChange($"moved-{Guid.NewGuid():N}@example.com", now);
            a.ConfirmEmailChange(now);
        },
        "ended-sessions" => a => a.RenewSessions(now),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [PostgresFact]
    public async Task With_the_default_switch_off_nothing_of_the_registration_by_code_runs()
    {
        await using var rig = new Rig(database, enabled: false, Limited(l => l.PerIpPerDay = 0));
        var email = Email();

        Assert.False(new SignInCodeConfiguration().SignUpEnabled);
        await rig.Request.HandleAsync(new RequestEmailCode(email), default);
        var message = rig.Sent.Single();
        // The request path is the old one: no budget unit taken, no language kept, never admitted.
        Assert.False(message.Admitted);
        Assert.Null(message.Language);

        // Even a message that claims to be admitted starts nothing for an address without an account.
        Assert.Equal(SignInCodeEmailOutcome.NotEligible, await rig.Worker.SendAsync(message with { Admitted = true }, default));
        Assert.Null(await TicketAsync(email));
        Assert.DoesNotContain(rig.Publisher.Published, p => p is AccountNoticeEmail);
        Assert.Null(await rig.Issue.HandleAsync(new IssueSignInCode(Guid.Empty, message.Id), default));
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, "123456", false, true, CurrentTerms), default));
        Assert.False(await HasAccountAsync(email));
    }

    [PostgresFact]
    public async Task A_code_for_an_address_without_an_account_creates_the_confirmed_account_and_the_session_once()
    {
        await using var rig = new Rig(database, enabled: true);
        var email = Email();

        var code = await MailedCodeAsync(rig, email);
        Assert.NotNull(code);
        Assert.True(rig.Sent.Single().Admitted);
        Assert.False(await HasAccountAsync(email));

        var outcome = await rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms, "en"), default);

        Assert.NotNull(outcome.User);
        Assert.True(outcome.User.IsNewAccount);
        Assert.Equal(email, outcome.User.Email);
        await using var db = database.NewContext();
        var account = await db.Identities.AsNoTracking().SingleAsync(i => i.Email == email);
        Assert.True(account.IsEmailConfirmed);
        Assert.Equal(CurrentTerms, account.TermsVersion);
        Assert.False(account.HasPassword);
        Assert.Equal(1, await db.UserSessions.CountAsync(s => s.UserId == account.Id));
        Assert.NotNull((await TicketAsync(email))!.ConsumedAt);

        // The code is used up: the same code does not sign in again, and no second account appears.
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default));
        Assert.Equal(1, await db.Identities.IgnoreQueryFilters().CountAsync(i => i.Email == email));
    }

    [PostgresTheory]
    [InlineData(false, "current")]
    [InlineData(true, "2026-12-05")]
    [InlineData(true, "")]
    [InlineData(true, null)]
    public async Task D18_a_missing_acceptance_or_another_terms_version_writes_nothing_and_leaves_the_code_unused(bool accept, string? version)
    {
        await using var rig = new Rig(database, enabled: true);
        var email = Email();
        var code = (await MailedCodeAsync(rig, email))!;
        var sent = version == "current" ? CurrentTerms : version;

        var error = await Assert.ThrowsAsync<TermsChangedException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, accept, sent), default));

        Assert.NotNull(error);
        Assert.False(await HasAccountAsync(email));
        var ticket = (await TicketAsync(email))!;
        Assert.Null(ticket.ConsumedAt);
        Assert.Equal(1, ticket.Attempts);
        // The same code, now with the version of the page, creates the account with that version.
        var outcome = await rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default);
        Assert.True(outcome.User!.IsNewAccount);
        await using var after = database.NewContext();
        Assert.Equal(CurrentTerms, (await after.Identities.AsNoTracking().SingleAsync(i => i.Email == email)).TermsVersion);
    }

    [PostgresFact]
    public async Task Wrong_codes_are_the_same_refusal_and_after_the_limit_not_even_the_right_code_works()
    {
        await using var rig = new Rig(database, enabled: true);
        var email = Email();
        var code = (await MailedCodeAsync(rig, email))!;
        var wrong = code == "000000" ? "000001" : "000000";

        // The last wrong code reaches the sign-in lock (429); the ones before are the plain refusal.
        for (var i = 0; i < Limits().MaxCodeAttempts; i++)
        {
            var attempt = Record.ExceptionAsync(() =>
                rig.SignIn.HandleAsync(new SignInWithEmailCode(email, wrong, false, true, CurrentTerms), default));
            var thrown = await attempt;
            Assert.True(thrown is InvalidSignInCodeException || (i > 0 && thrown is TooManySignInAttemptsException), thrown?.GetType().Name);
        }

        await Assert.ThrowsAnyAsync<Exception>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default));
        Assert.False(await HasAccountAsync(email));

        static SignUpLimitsConfiguration Limits() => new();
    }

    [PostgresFact]
    public async Task The_activation_limit_refuses_after_a_right_code_and_the_code_stays_unused()
    {
        await using var rig = new Rig(database, enabled: true, Limited(l => l.ActivationsPerIpPerDay = 0));
        var email = Email();
        var code = (await MailedCodeAsync(rig, email))!;

        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default));

        Assert.False(await HasAccountAsync(email));
        Assert.Null((await TicketAsync(email))!.ConsumedAt);
    }

    [PostgresFact]
    public async Task Every_accepted_request_takes_one_network_unit_and_a_request_over_the_limit_is_answered_but_never_admitted()
    {
        await using var rig = new Rig(database, enabled: true, Limited(l => l.PerIpPerDay = 2));
        var existing = Email();
        await using (var seed = database.NewContext())
        {
            var role = await seed.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
            var user = new _Identity(existing, "hashed:fixture", role.Id, "1", DateTime.UtcNow);
            user.ConfirmEmail(DateTime.UtcNow);
            seed.Identities.Add(user);
            await seed.SaveChangesAsync();
        }

        var absent = Email();
        var another = Email();
        await rig.Request.HandleAsync(new RequestEmailCode(existing), default);
        await rig.Request.HandleAsync(new RequestEmailCode(absent), default);
        await rig.Request.HandleAsync(new RequestEmailCode(another), default);

        // The same work for a known and an unknown address: both took a unit; the third found the budget used.
        Assert.Equal([true, true, false], rig.Sent.Select(m => m.Admitted));
        await using var db = database.NewContext();
        Assert.Equal(2, (await db.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == $"ip:{rig.Network}")).Count);

        // Over the budget an existing account still gets its code, a new address gets nothing.
        var messages = rig.Sent.ToList();
        Assert.Equal(SignInCodeEmailOutcome.Sent, await rig.Worker.SendAsync(messages[0], default));
        Assert.Equal(SignInCodeEmailOutcome.Sent, await rig.Worker.SendAsync(messages[1], default));
        Assert.Equal(SignInCodeEmailOutcome.NotEligible, await rig.Worker.SendAsync(messages[2], default));
        Assert.Null(await TicketAsync(another));
        Assert.NotNull(await TicketAsync(absent));
    }

    [PostgresFact]
    public async Task A_confirmed_account_keeps_the_old_path_and_gets_no_registration_ticket()
    {
        await using var rig = new Rig(database, enabled: true);
        var email = Email();
        Guid id;
        await using (var seed = database.NewContext())
        {
            var role = await seed.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
            var user = new _Identity(email, "hashed:owner-password", role.Id, "1", DateTime.UtcNow);
            user.ConfirmEmail(DateTime.UtcNow);
            seed.Identities.Add(user);
            await seed.SaveChangesAsync();
            id = user.Id;
        }

        await rig.Request.HandleAsync(new RequestEmailCode(email), default);
        var message = rig.Sent.Single();
        Assert.Equal(SignInCodeEmailOutcome.Sent, await rig.Worker.SendAsync(message, default));
        var notice = rig.Publisher.Published.OfType<AccountNoticeEmail>().Single();
        Assert.Equal(id, notice.UserId);
        Assert.Null(await TicketAsync(email));

        // A registration code of this address does not exist: the issue path for "no account" makes nothing.
        Assert.Null(await rig.Issue.HandleAsync(new IssueSignInCode(Guid.Empty, message.Id), default));
        // And the typed code of a confirmed account is judged by its own table, with the terms ignored.
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, "123456", false, true, CurrentTerms), default));
        await using var db = database.NewContext();
        var account = await db.Identities.AsNoTracking().SingleAsync(i => i.Id == id);
        Assert.Equal(("hashed:owner-password", "1"), (account.Password, account.TermsVersion));
    }

    [PostgresFact]
    public async Task An_unconfirmed_old_row_is_claimed_through_the_code_and_a_blocked_or_deleted_one_is_not_mailed()
    {
        await using var rig = new Rig(database, enabled: true);
        var unconfirmed = Email();
        var blocked = Email();
        await using (var seed = database.NewContext())
        {
            var role = await seed.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
            seed.Identities.Add(new _Identity(unconfirmed, "hashed:someone-else", role.Id, "1", DateTime.UtcNow));
            var other = new _Identity(blocked, "hashed:someone-else", role.Id, "1", DateTime.UtcNow);
            other.Block(null, null, true, Guid.NewGuid(), DateTime.UtcNow);
            seed.Identities.Add(other);
            await seed.SaveChangesAsync();
        }

        var code = await MailedCodeAsync(rig, unconfirmed);
        Assert.NotNull(code);
        Assert.Null(await MailedCodeAsync(rig, blocked, expectIssued: false));
        Assert.Null(await TicketAsync(blocked));

        var outcome = await rig.SignIn.HandleAsync(new SignInWithEmailCode(unconfirmed, code, false, true, CurrentTerms), default);
        Assert.True(outcome.User!.IsNewAccount);
        await using var db = database.NewContext();
        var claimed = await db.Identities.AsNoTracking().SingleAsync(i => i.Email == unconfirmed);
        Assert.True(claimed.IsEmailConfirmed);
        Assert.NotEqual("hashed:someone-else", claimed.Password);
    }

    [PostgresFact]
    public async Task Mailers_request_makes_a_code_only_for_a_code_ticket_of_its_own_generation_while_the_switch_is_on()
    {
        await using var rig = new Rig(database, enabled: true);
        var email = Email();
        await MailedCodeAsync(rig, email);
        var message = rig.Sent.Single();

        // Another generation, a link ticket and an unknown request get nothing.
        Assert.Null(await rig.Issue.HandleAsync(new IssueSignInCode(Guid.Empty, Guid.NewGuid()), default));
        var linkEmail = Email();
        var linkRequest = Guid.NewGuid();
        await using (var db = database.NewContext())
        {
            await new PostgresSignUpTicketRepository(db).TryIssueAsync(linkEmail, linkRequest, SignUpMethod.Link, "pl",
                DateTime.UtcNow, TimeSpan.FromMinutes(10), TimeSpan.Zero, default);
        }

        Assert.Null(await rig.Issue.HandleAsync(new IssueSignInCode(Guid.Empty, linkRequest), default));

        // Switched off after the ticket was stored: the issue path answers nothing.
        rig.Features.SignUpEnabled = false;
        Assert.Null(await rig.Issue.HandleAsync(new IssueSignInCode(Guid.Empty, message.Id), default));
    }

    [PostgresTheory]
    [MemberData(nameof(ChangesAfterTheActivation))]
    public async Task T1_a_change_between_the_activation_and_the_second_read_starts_no_session(string change, bool claimed)
    {
        var email = "";
        Guid? changed = null;
        var hook = new SessionHook(beforeSession: false, async () => changed = await ChangeAccountAsync(email, Change(change, DateTime.UtcNow)));
        await using var rig = new Rig(database, enabled: true, null, null, hook.Interceptors);
        (email, var code, var oldId) = await PrepareAsync(rig, claimed);

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default));

        Assert.Equal(1, hook.Fired);
        Assert.NotNull(changed);
        if (claimed) Assert.Equal(oldId, changed);
        await AssertChangeVisibleAsync(change, changed!.Value);
        await AssertNoSessionAsync(rig, email, changed.Value);
    }

    [PostgresFact]
    public async Task T2_another_account_with_the_same_address_and_the_same_stamp_starts_no_session()
    {
        var email = "";
        Guid? replaced = null;
        Guid? replacement = null;
        var hook = new SessionHook(beforeSession: false, async () =>
        {
            await using var db = database.NewContext();
            var old = await db.Identities.IgnoreQueryFilters().SingleAsync(i => i.Email == email);
            var stamp = old.AccessStamp;
            replaced = old.Id;
            db.Identities.Remove(old);
            await db.SaveChangesAsync();
            var role = await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
            var other = new _Identity(email, "hashed:another", role.Id, "1", DateTime.UtcNow);
            other.ConfirmEmail(DateTime.UtcNow);
            db.Identities.Add(other);
            db.Entry(other).Property(nameof(_Identity.AccessStamp)).CurrentValue = stamp;
            await db.SaveChangesAsync();
            replacement = other.Id;
        });
        await using var rig = new Rig(database, enabled: true, null, null, hook.Interceptors);
        (email, var code, _) = await PrepareAsync(rig, claimed: false);

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default));

        Assert.Equal(1, hook.Fired);
        Assert.NotEqual(replaced, replacement);
        await using (var db = database.NewContext())
        {
            var now = await db.Identities.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Email == email);
            Assert.Equal(replacement, now.Id);
        }

        await AssertNoSessionAsync(rig, email, replacement!.Value);
        await AssertNoSessionAsync(rig, email, replaced!.Value);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task T3_a_block_between_the_second_read_and_the_session_transaction_starts_no_session(bool claimed)
    {
        var email = "";
        Guid? changed = null;
        var hook = new SessionHook(beforeSession: true,
            async () => changed = await ChangeAccountAsync(email, Change("block", DateTime.UtcNow)));
        await using var rig = new Rig(database, enabled: true, null, null, hook.Interceptors);
        (email, var code, _) = await PrepareAsync(rig, claimed);

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() =>
            rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default));

        Assert.Equal(1, hook.Fired);
        await AssertChangeVisibleAsync("block", changed!.Value);
        await AssertNoSessionAsync(rig, email, changed.Value);
    }

    [PostgresTheory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task T4_an_unchanged_account_gets_one_session_for_the_activated_id_with_its_stamp_and_modules(bool claimed, bool denied)
    {
        var email = "";
        var hook = new SessionHook(beforeSession: false, () => Task.CompletedTask);
        await using var rig = new Rig(database, enabled: true, null, null, [.. hook.Interceptors]);
        (email, var code, var oldId) = await PrepareAsync(rig, claimed);
        if (denied)
        {
            await ChangeAccountAsync(email, a => a.SetDeniedModules(["photodrop"], DateTime.UtcNow));
        }

        var outcome = await rig.SignIn.HandleAsync(new SignInWithEmailCode(email, code, false, true, CurrentTerms), default);

        Assert.Equal(1, hook.Fired);
        Assert.True(outcome.User!.IsNewAccount);
        await using var db = database.NewContext();
        var account = await db.Identities.AsNoTracking().SingleAsync(i => i.Email == email);
        if (claimed) Assert.Equal(oldId, account.Id);
        Assert.Equal(1, await db.UserSessions.CountAsync(s => s.UserId == account.Id));
        var issued = Assert.Single(rig.Authenticator.Issued);
        Assert.Equal((account.Id, account.AccessStamp), (issued.Id, issued.Stamp));
        Assert.Equal(denied ? ["photodrop"] : [], Assert.Single(rig.Authenticator.DeniedModules));
        Assert.Equal(denied ? ["photodrop"] : [], outcome.User.DeniedModules.OrderBy(m => m));
    }

    private async Task AssertChangeVisibleAsync(string change, Guid id)
    {
        await using var db = database.NewContext();
        var account = await db.Identities.IgnoreQueryFilters().AsNoTracking().Include(i => i.DeniedModules).SingleAsync(i => i.Id == id);
        switch (change)
        {
            case "block": Assert.NotNull(account.BlockedAt); break;
            case "password": Assert.NotNull(account.PasswordChangedAt); break;
            case "denied-module": Assert.Single(account.DeniedModules); break;
            case "address": Assert.StartsWith("moved-", account.Email); break;
            default: Assert.NotNull(account.AccessChangedAt); break;
        }
    }

}
