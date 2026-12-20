using Identity.Application.Messages;
using Identity.Application.Queries.SignUp;
using Identity.Application.Services;
using Identity.Core.Preferences;
using Mailer.Contracts;
using ActionTokens.Contracts;
using Identity.Application.Admin;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Security;
using Identity.Core.Repositories;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MyApp.Identity.Tests.Unit;

/// <summary>
/// The sign-up from a proven mailbox (plan §1.4, §4.2) on a real PostgreSQL: one account for one ticket however many requests
/// present it, the takeover of an unconfirmed account, and the order of the row locks against a password reset, an administrator
/// and a concurrent creation of the same address. Component checks with test data; skipped without the local PostgreSQL.
/// </summary>
public sealed class MailboxSignUpTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static string Email() => $"mailbox-{Guid.NewGuid():N}@example.com";
    private static readonly byte[] Hash = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    /// <summary>The activation counters live in the shared test database for the whole day: only the limit test sets a low one.</summary>
    private static SignUpLimitsConfiguration Unlimited => new() { ActivationsPerIpPerDay = 1_000_000, ActivationsGlobalPerDay = 1_000_000 };

    private sealed class Rig : IAsyncDisposable
    {
        public Rig(PostgresDatabase database, SignUpLimitsConfiguration? limits = null, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] faults)
        {
            var gate = new CommitGate();
            Gate = gate;
            Db = database.NewContext([gate, .. faults]);
            Publisher = new DbOutboxPublisher(Db);
            SignUp = new MailboxSignUp(new PostgresSignUpTicketRepository(Db), new PostgresSignUpCounterRepository(Db),
                new PostgresAccountRepository(Db), new PostgresUserIdentityRepository(Db), new PostgresRoleRepository(Db),
                new PostgresUserSessionRepository(Db, new PostgresKnownBrowserRepository(Db), NullLogger<PostgresUserSessionRepository>.Instance),
                new PostgresEmailSignInCodeRepository(Db), Publisher, new UnitOfWork(Db), new FakePasswordManager(),
                TimeProvider.System, Options.Create(limits ?? Unlimited), Options.Create(new TermsConfiguration()));
        }

        public IdentityDbContext Db { get; }
        public CommitGate Gate { get; }
        public DbOutboxPublisher Publisher { get; }
        public MailboxSignUp SignUp { get; }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private async Task<Guid> IssueCodeAsync(string email)
    {
        await using var db = database.NewContext();
        var requestId = Guid.NewGuid();
        var tickets = new PostgresSignUpTicketRepository(db);
        await tickets.TryIssueAsync(email, requestId, SignUpMethod.Code, "en", DateTime.UtcNow, TimeSpan.FromMinutes(10), TimeSpan.Zero, default);
        await tickets.TryIssueCodeAsync(requestId, Hash, "protected-key", DateTime.UtcNow, default);
        return requestId;
    }

    private async Task<byte[]> IssueLinkAsync(string email)
    {
        await using var db = database.NewContext();
        var secret = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();
        var requestId = Guid.NewGuid();
        var tickets = new PostgresSignUpTicketRepository(db);
        await tickets.TryIssueAsync(email, requestId, SignUpMethod.Link, "pl", DateTime.UtcNow, TimeSpan.FromMinutes(30), TimeSpan.Zero, default);
        await tickets.TryIssueLinkAsync(requestId, secret, DateTime.UtcNow, TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60), default);
        return secret;
    }

    private static MailboxSignUpRequest Code(string email, Guid requestId) =>
        new(SignUpMethod.Code, email, requestId, null, null, "203.0.113.7");

    private static MailboxSignUpRequest Link(byte[] secret, string? password = "hashed:chosen-password") =>
        new(SignUpMethod.Link, null, Guid.Empty, secret, password, "203.0.113.7");

    private async Task<SignUpTicket> TicketAsync(string email)
    {
        await using var db = database.NewContext();
        return await db.SignUpTickets.AsNoTracking().SingleAsync(t => t.Email == email);
    }

    private async Task<List<_Identity>> AccountsAsync(string email)
    {
        await using var db = database.NewContext();
        return await db.Identities.IgnoreQueryFilters().AsNoTracking().Where(u => u.Email == email).ToListAsync();
    }

    private async Task<string> AddAccountAsync(Action<_Identity>? configure = null, bool confirmed = false)
    {
        await using var db = database.NewContext();
        var email = Email();
        var role = await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
        var user = new _Identity(email, "hashed:typed-by-someone-else", role.Id, "1", DateTime.UtcNow);
        if (confirmed) user.ConfirmEmail(DateTime.UtcNow);
        configure?.Invoke(user);
        db.Identities.Add(user);
        await db.SaveChangesAsync();
        return email;
    }

    [PostgresTheory]
    [InlineData("missing", AccountNoticeKind.SignUpLink)]
    [InlineData("unconfirmed", AccountNoticeKind.SignUpLink)]
    [InlineData("confirmed", AccountNoticeKind.AccountExists)]
    [InlineData("blocked", null)]
    [InlineData("deleted", null)]
    public async Task Registration_requests_and_resends_leave_every_account_row_untouched(string state, AccountNoticeKind? kind)
    {
        var now = DateTime.UtcNow;
        var email = state switch
        {
            "missing" => Email(),
            "confirmed" => await AddAccountAsync(confirmed: true),
            "blocked" => await AddAccountAsync(u => u.Block(now.AddHours(1), null, false, Guid.NewGuid(), now)),
            "deleted" => await AddAccountAsync(u => u.MarkDeleted(Guid.NewGuid(), now)),
            _ => await AddAccountAsync(),
        };
        var before = await AccountRowAsync(email);
        await using var rig = new Rig(database);
        var db = rig.Db;
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(now));
        var publisher = new FakeMessagePublisher();
        var counters = new PostgresSignUpCounterRepository(db);
        var tickets = new PostgresSignUpTicketRepository(db);
        var accounts = new PostgresAccountRepository(db);
        var unit = new UnitOfWork(db);
        var worker = new SignUpEmails(accounts, new PostgresUserIdentityRepository(db), counters, tickets, publisher, unit,
            RegistrationLinks, Options.Create(Unlimited), LinkEnabled, clock);
        var handler = new SignUpHandler(counters, publisher, unit, new FakeRequestClient(), new FakeRequestLanguage(UserLanguage.En),
            clock, LinkEnabled, Options.Create(new SignUpLimitsConfiguration { GlobalPerDay = 1_000_000, PerIpPerDay = 1_000_000 }));

        for (var index = 0; index < 2; index++)
        {
            await handler.HandleAsync(new SignUp(email), default);
            var request = Assert.IsType<SendAccountEmail>(publisher.Published.Last());
            Assert.Equal((Guid.Empty, AccountEmailKind.SignUp, email, "en"), (request.UserId, request.Kind, request.Email, request.Language));
            await worker.SendAsync(request, default);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(before, await AccountRowAsync(email));
        var notices = publisher.Published.OfType<AccountNoticeEmail>().ToList();
        if (kind is null)
        {
            Assert.Empty(notices);
            Assert.Null(await tickets.GetAsync(email, default));
            return;
        }

        Assert.Equal(2, notices.Count);
        Assert.All(notices, notice =>
        {
            Assert.Equal(kind.Value, notice.Kind);
            Assert.Equal((email, "en"), (notice.Email, notice.Language));
            if (kind == AccountNoticeKind.SignUpLink) Assert.Null(notice.ActionUrl);
            else Assert.Equal("https://fr-tech.pl/login", notice.ActionUrl);
        });
        var ticket = await tickets.GetAsync(email, default);
        if (kind == AccountNoticeKind.SignUpLink)
        {
            Assert.NotNull(ticket);
            Assert.Null(ticket.SecretHash);
            Assert.Equal(notices[^1].Id, ticket.RequestId);
        }
        else
        {
            Assert.Null(ticket);
        }
    }

    [PostgresFact]
    public async Task A_new_link_replaces_the_previous_secret_and_the_terms_failure_preserves_the_current_link()
    {
        var email = Email();
        var now = DateTime.UtcNow;
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(now));
        await using var rig = new Rig(database);
        var db = rig.Db;
        var tickets = new PostgresSignUpTicketRepository(db);
        var secrets = new SignUpTicketSecrets(tickets, new FakeSignInCodeKeys(), clock, Options.Create(Unlimited));
        var accounts = new PostgresAccountRepository(db);
        var issuer = new IssueSignUpLinkHandler(secrets, accounts, new UnitOfWork(db), RegistrationLinks, LinkEnabled, clock);
        var requestId = Guid.NewGuid();
        await tickets.TryIssueAsync(email, requestId, SignUpMethod.Link, "pl", now, TimeSpan.FromMinutes(30), TimeSpan.Zero, default);
        var first = Assert.IsType<SignUpLinkDelivery>(await issuer.HandleAsync(new IssueSignUpLink(requestId), default));
        var second = Assert.IsType<SignUpLinkDelivery>(await issuer.HandleAsync(new IssueSignUpLink(requestId), default));
        var latest = new Uri(second.Url).Fragment["#token=".Length..];
        Assert.Equal(43, latest.Length);
        Assert.NotEqual(first.Url, second.Url);
        Assert.Equal(SignUpTicketSecrets.LinkHash(latest), (await TicketAsync(email)).SecretHash);

        var complete = new CompleteSignUpHandler(rig.SignUp, new FakePasswordManager(), new FakeRequestClient(), LinkEnabled,
            Options.Create(new TermsConfiguration()));
        var command = new CompleteSignUp(latest, "chosen-password9", true, "obsolete", "en");
        await Assert.ThrowsAsync<TermsChangedException>(() => complete.HandleAsync(command, default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
            complete.HandleAsync(command with { TermsVersion = "2026-12-07", Token = new Uri(first.Url).Fragment["#token=".Length..] }, default));
        Assert.Null(await AccountRowAsync(email));

        await complete.HandleAsync(command with { TermsVersion = "2026-12-07" }, default);
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => complete.HandleAsync(command with { TermsVersion = "2026-12-07" }, default));
        Assert.Null(await issuer.HandleAsync(new IssueSignUpLink(requestId), default));
        var stored = await db.Identities.Include(u => u.Preferences).AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.True(stored.IsEmailConfirmed);
        Assert.Equal("2026-12-07", stored.TermsVersion);
        Assert.Equal(UserLanguage.En, stored.Preferences?.Language);
    }

    [PostgresFact]
    public async Task Cooldown_or_full_daily_quota_does_not_replace_the_ticket_or_reserve_an_extra_delivery()
    {
        var email = Email();
        var now = DateTime.UtcNow;
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(now));
        await using var rig = new Rig(database);
        var db = rig.Db;
        var tickets = new PostgresSignUpTicketRepository(db);
        var publisher = new FakeMessagePublisher();
        var worker = new SignUpEmails(new PostgresAccountRepository(db), new PostgresUserIdentityRepository(db),
            new PostgresSignUpCounterRepository(db), tickets, publisher, new UnitOfWork(db), RegistrationLinks,
            Options.Create(new SignUpLimitsConfiguration { PerAddressPerDay = 1 }), LinkEnabled, clock);

        SendAccountEmail Request() => new(Guid.NewGuid(), Guid.Empty, AccountEmailKind.SignUp, email, "pl", clock.GetUtcNow().UtcDateTime);
        var first = Request();
        Assert.Equal(AccountEmailOutcome.Sent, await worker.SendAsync(first, default));
        Assert.Equal(AccountEmailOutcome.Throttled, await worker.SendAsync(Request(), default));
        clock.Advance(TimeSpan.FromMinutes(1));

        await using var transaction = await db.Database.BeginTransactionAsync();
        Assert.Equal(AccountEmailOutcome.Throttled, await worker.SendAsync(Request(), default));
        await transaction.CommitAsync();
        Assert.Equal(first.Id, (await TicketAsync(email)).RequestId);
        Assert.Single(publisher.Published);
        var cooldownAt = await db.SignUpCounters.Where(c => c.Key == $"cooldown:{email}")
            .Select(c => c.WindowStartedAt).SingleAsync();
        Assert.Equal(now.Ticks / 10, cooldownAt.Ticks / 10);
    }

    [PostgresFact]
    public async Task The_default_flag_refuses_registration_issuance_and_activation()
    {
        var email = Email();
        await using var rig = new Rig(database);
        var db = rig.Db;
        var tickets = new PostgresSignUpTicketRepository(db);
        var accounts = new PostgresAccountRepository(db);
        var unit = new UnitOfWork(db);
        var counters = new PostgresSignUpCounterRepository(db);
        var publisher = new FakeMessagePublisher();
        var feature = Options.Create(new SignInCodeConfiguration());
        var clock = TimeProvider.System;
        var req = new SignUpHandler(counters, publisher, unit, new FakeRequestClient(), new FakeRequestLanguage(null),
            clock, feature, Options.Create(Unlimited));
        var secrets = new SignUpTicketSecrets(tickets, new FakeSignInCodeKeys(), clock, Options.Create(Unlimited));
        var issue = new IssueSignUpLinkHandler(secrets, accounts, unit, RegistrationLinks, feature, clock);
        var complete = new CompleteSignUpHandler(rig.SignUp, new FakePasswordManager(), new FakeRequestClient(), feature,
            Options.Create(new TermsConfiguration()));
        var requestId = Guid.NewGuid();
        await tickets.TryIssueAsync(email, requestId, SignUpMethod.Link, "pl", DateTime.UtcNow, TimeSpan.FromMinutes(30),
            TimeSpan.Zero, default);

        await Assert.ThrowsAsync<SignUpUnavailableException>(() => req.HandleAsync(new SignUp(email), default));
        Assert.Null(await issue.HandleAsync(new IssueSignUpLink(requestId), default));
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
            complete.HandleAsync(new CompleteSignUp(new string('a', 43), "chosen-password9", true, "2026-12-07"), default));
        Assert.Empty(publisher.Published);
        Assert.Null((await TicketAsync(email)).SecretHash);
        Assert.Null(await AccountRowAsync(email));
    }

    private static Microsoft.Extensions.Options.IOptions<SignInCodeConfiguration> LinkEnabled =>
        Options.Create(new SignInCodeConfiguration { SignUpLinkEnabled = true });

    private static Microsoft.Extensions.Options.IOptions<AccountLinksConfiguration> RegistrationLinks =>
        Options.Create(new AccountLinksConfiguration
        {
            CompleteSignUpUrl = "https://fr-tech.pl/complete-sign-up",
            SignInUrl = "https://fr-tech.pl/login",
            ForgotPasswordUrl = "https://fr-tech.pl/forgot-password",
        });

    private async Task<string?> AccountRowAsync(string email)
    {
        await using var db = database.NewContext();
        return await db.Database.SqlQuery<string>($"""
            SELECT row_to_json(i)::text AS "Value" FROM "Identities" i WHERE i."Email" = {email}
            """).SingleOrDefaultAsync();
    }

    // --- one ticket, one account ---

    [PostgresFact]
    public async Task A_code_creates_a_confirmed_account_with_a_password_nobody_knows_and_works_once()
    {
        var email = Email();
        var requestId = await IssueCodeAsync(email);
        await using var first = new Rig(database);

        var result = await first.SignUp.ActivateAsync(Code(email, requestId), default);

        Assert.True(result.Created);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.True(account.IsEmailConfirmed);
        Assert.False(account.HasPassword);
        Assert.NotNull(account.TermsAcceptedAt);
        Assert.NotNull((await TicketAsync(email)).ConsumedAt);

        await using var again = new Rig(database);
        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => again.SignUp.ActivateAsync(Code(email, requestId), default));
        Assert.Single(await AccountsAsync(email));
    }

    [PostgresFact]
    public async Task The_same_code_presented_in_parallel_creates_exactly_one_account()
    {
        var email = Email();
        var requestId = await IssueCodeAsync(email);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var rig = new Rig(database);
            try
            {
                await rig.SignUp.ActivateAsync(Code(email, requestId), default);
                return true;
            }
            catch (InvalidSignInCodeException)
            {
                return false;
            }
        }));

        Assert.Equal(1, outcomes.Count(o => o));
        Assert.Single(await AccountsAsync(email));
    }

    [PostgresFact]
    public async Task The_same_link_clicked_in_parallel_creates_exactly_one_account_with_the_chosen_password()
    {
        var email = Email();
        var secret = await IssueLinkAsync(email);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var rig = new Rig(database);
            try
            {
                await rig.SignUp.ActivateAsync(Link(secret), default);
                return true;
            }
            catch (InvalidAccountLinkException)
            {
                return false;
            }
        }));

        Assert.Equal(1, outcomes.Count(o => o));
        var account = Assert.Single(await AccountsAsync(email));
        Assert.Equal(("hashed:chosen-password", true), (account.Password, account.HasPassword));
    }

    [PostgresFact]
    public async Task A_newer_code_replaces_the_older_one()
    {
        var email = Email();
        var older = await IssueCodeAsync(email);
        var newer = await IssueCodeAsync(email);
        await using var rig = new Rig(database);

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => rig.SignUp.ActivateAsync(Code(email, older), default));
        Assert.Empty(await AccountsAsync(email));
        await using var second = new Rig(database);
        Assert.True((await second.SignUp.ActivateAsync(Code(email, newer), default)).Created);
    }

    // --- the takeover of an unconfirmed account ---

    [PostgresFact]
    public async Task A_proven_mailbox_takes_over_an_unconfirmed_account_and_ends_everything_its_creator_had()
    {
        var (userId, victim, keeper) = await database.TwoDevicesAsync();
        string email;
        (string Password, Guid Stamp, Guid RoleId) before;
        await using (var read = database.NewContext())
        {
            var user = await read.Identities.AsNoTracking().SingleAsync(u => u.Id == userId);
            (email, before) = (user.Email, (user.Password, user.AccessStamp, user.RoleId));
        }

        var secret = await IssueLinkAsync(email);
        await using var rig = new Rig(database);
        var result = await rig.SignUp.ActivateAsync(Link(secret), default);

        Assert.False(result.Created);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.Equal((userId, before.RoleId), (account.Id, account.RoleId));
        Assert.NotEqual(before.Password, account.Password);
        Assert.NotEqual(before.Stamp, account.AccessStamp);
        Assert.Equal(("hashed:chosen-password", true, true), (account.Password, account.HasPassword, account.IsEmailConfirmed));
        Assert.True(await database.SessionRevokedAsync(victim.SessionId));
        Assert.True(await database.SessionRevokedAsync(keeper.SessionId));
        Assert.Equal(0, await database.ActiveTokensAsync(victim.SessionId) + await database.ActiveTokensAsync(keeper.SessionId));
    }

    [PostgresFact]
    public async Task A_reset_link_issued_before_the_takeover_is_refused_afterwards()
    {
        var email = await AddAccountAsync();
        Guid userId;
        Guid oldStamp;
        await using (var read = database.NewContext())
        {
            var user = await read.Identities.AsNoTracking().SingleAsync(u => u.Email == email);
            (userId, oldStamp) = (user.Id, user.AccessStamp);
        }

        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "old")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "old")] = oldStamp;
        var secret = await IssueLinkAsync(email);
        await using (var claim = new Rig(database))
        {
            await claim.SignUp.ActivateAsync(Link(secret), default);
        }

        await using var reset = database.NewRequest();
        var handler = ResetFor(reset, tokens);
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => handler.HandleAsync(new ResetPassword("old", "attacker-password"), default));

        Assert.Equal("hashed:chosen-password", Assert.Single(await AccountsAsync(email)).Password);
    }

    // --- states that are never changed; the ticket stays usable ---

    public static TheoryData<string> RefusedStates => ["confirmed", "blocked", "deleted", "deactivated"];

    [PostgresTheory]
    [MemberData(nameof(RefusedStates))]
    public async Task An_account_that_is_not_an_unconfirmed_one_is_left_untouched_and_the_ticket_stays_unused(string state)
    {
        var email = await AddAccountAsync(user =>
        {
            var now = DateTime.UtcNow;
            switch (state)
            {
                case "confirmed": user.ConfirmEmail(now); break;
                case "blocked": user.Block(null, null, false, Guid.NewGuid(), now); break;
                case "deleted": user.MarkDeleted(Guid.NewGuid(), now); break;
                default: user.Deactivate(now); break;
            }
        });
        var before = Assert.Single(await AccountsAsync(email));
        var secret = await IssueLinkAsync(email);
        await using var rig = new Rig(database);

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => rig.SignUp.ActivateAsync(Link(secret), default));

        var after = Assert.Single(await AccountsAsync(email));
        Assert.Equal((before.Password, before.AccessStamp, before.EmailConfirmedAt), (after.Password, after.AccessStamp, after.EmailConfirmedAt));
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    [PostgresFact]
    public async Task Exceeding_the_activation_limit_rolls_the_ticket_back_and_creates_nothing()
    {
        var limits = new SignUpLimitsConfiguration { ActivationsPerIpPerDay = 1, ActivationsGlobalPerDay = 1_000_000 };
        var (first, second) = (Email(), Email());
        var (firstId, secondId) = (await IssueCodeAsync(first), await IssueCodeAsync(second));
        // The per-client key is the same for both, whatever the global counter holds.
        var request = (string email, Guid id) => new MailboxSignUpRequest(SignUpMethod.Code, email, id, null, null, $"198.51.100.{Math.Abs(first.GetHashCode()) % 200}");

        await using (var one = new Rig(database, limits))
        {
            await one.SignUp.ActivateAsync(request(first, firstId), default);
        }

        await using var two = new Rig(database, limits);
        await Assert.ThrowsAsync<TooManySignInAttemptsException>(() => two.SignUp.ActivateAsync(request(second, secondId), default));

        Assert.Empty(await AccountsAsync(second));
        Assert.Null((await TicketAsync(second)).ConsumedAt);
    }

    // --- collisions, both orders ---

    /// <summary>The takeover is committing (it holds the row); a reset with the link of the old stamp waits and is refused.</summary>
    [PostgresFact]
    public async Task A_reset_that_starts_while_the_takeover_commits_waits_and_is_refused()
    {
        var email = await AddAccountAsync();
        Guid userId, oldStamp;
        await using (var read = database.NewContext())
        {
            var user = await read.Identities.AsNoTracking().SingleAsync(u => u.Email == email);
            (userId, oldStamp) = (user.Id, user.AccessStamp);
        }

        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "old")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "old")] = oldStamp;
        var secret = await IssueLinkAsync(email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(Link(secret), default);
        await claim.Gate.Reached;

        await using var reset = database.NewRequest();
        var handler = ResetFor(reset, tokens);
        var resetting = handler.HandleAsync(new ResetPassword("old", "attacker-password"), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(resetting.IsCompleted, "the reset must wait for the takeover that holds the account row");
        release();

        await claiming;
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => resetting);
        Assert.Equal("hashed:chosen-password", Assert.Single(await AccountsAsync(email)).Password);
    }

    /// <summary>A reset of a confirmed account is committing; a takeover started meanwhile waits, then finds a confirmed account.</summary>
    [PostgresFact]
    public async Task A_takeover_that_starts_while_a_reset_commits_waits_and_is_refused()
    {
        var email = await AddAccountAsync(confirmed: true);
        Guid userId, stamp;
        await using (var read = database.NewContext())
        {
            var user = await read.Identities.AsNoTracking().SingleAsync(u => u.Email == email);
            (userId, stamp) = (user.Id, user.AccessStamp);
        }

        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "t")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "t")] = stamp;
        await using var reset = database.NewRequest();
        var handler = ResetFor(reset, tokens);
        var release = reset.Gate.Hold();
        var resetting = handler.HandleAsync(new ResetPassword("t", "owner-password"), default);
        await reset.Gate.Reached;

        var secret = await IssueLinkAsync(email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(Link(secret), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted, "the takeover must wait for the reset that holds the account row");
        release();

        await resetting;
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => claiming);
        Assert.Equal("hashed:owner-password", Assert.Single(await AccountsAsync(email)).Password);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    private ConfirmUserEmailHandler AdminConfirm(Rig rig) =>
        new(new AdminUserChanges(new PostgresAdminUserRepository(rig.Db), rig.Publisher, TimeProvider.System,
                Options.Create(new AdministrationConfiguration())),
            new UnitOfWork(rig.Db), new FakePasswordManager(),
            new PostgresUserSessionRepository(rig.Db, new PostgresKnownBrowserRepository(rig.Db), NullLogger<PostgresUserSessionRepository>.Instance),
            new PostgresEmailSignInCodeRepository(rig.Db));

    /// <summary>The administrator confirms first (holding the row); the takeover waits and finds a confirmed account.</summary>
    [PostgresFact]
    public async Task A_takeover_that_starts_while_an_administrator_confirms_is_refused()
    {
        var email = await AddAccountAsync();
        Guid userId;
        await using (var read = database.NewContext())
        {
            userId = (await read.Identities.AsNoTracking().SingleAsync(u => u.Email == email)).Id;
        }

        await using var admin = new Rig(database);
        var release = admin.Gate.Hold();
        var confirming = AdminConfirm(admin).HandleAsync(new ConfirmUserEmail(Guid.NewGuid(), userId), default);
        await admin.Gate.Reached;

        var secret = await IssueLinkAsync(email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(Link(secret), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        release();

        await confirming;
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => claiming);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.False(account.HasPassword);
        Assert.NotEqual("hashed:typed-by-someone-else", account.Password);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    /// <summary>The takeover commits first; the administrator's confirmation then changes nothing (the account is confirmed).</summary>
    [PostgresFact]
    public async Task An_administrator_confirmation_that_starts_while_a_takeover_commits_changes_nothing()
    {
        var email = await AddAccountAsync();
        Guid userId;
        await using (var read = database.NewContext())
        {
            userId = (await read.Identities.AsNoTracking().SingleAsync(u => u.Email == email)).Id;
        }

        var secret = await IssueLinkAsync(email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(Link(secret), default);
        await claim.Gate.Reached;

        await using var admin = new Rig(database);
        var confirming = AdminConfirm(admin).HandleAsync(new ConfirmUserEmail(Guid.NewGuid(), userId), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(confirming.IsCompleted);
        release();

        await claiming;
        await confirming;
        var account = Assert.Single(await AccountsAsync(email));
        Assert.Equal(("hashed:chosen-password", true), (account.Password, account.HasPassword));
    }

    /// <summary>An administrator blocks the account (holding the row); the takeover waits and is refused.</summary>
    [PostgresFact]
    public async Task A_takeover_that_starts_while_the_account_is_being_blocked_is_refused()
    {
        var email = await AddAccountAsync();
        await using var blocking = database.NewContext();
        await using var transaction = await blocking.Database.BeginTransactionAsync();
        await blocking.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Identities" SET "BlockedAt" = {DateTime.UtcNow}, "AccessStamp" = {Guid.NewGuid()} WHERE "Email" = {email}""");

        var secret = await IssueLinkAsync(email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(Link(secret), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        await transaction.CommitAsync();

        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => claiming);
        Assert.False(Assert.Single(await AccountsAsync(email)).IsEmailConfirmed);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    /// <summary>The same address is created elsewhere (e.g. with Google) while the sign-up waits on the unique index.</summary>
    [PostgresFact]
    public async Task An_account_created_for_the_same_address_at_the_same_time_wins_and_the_ticket_stays_unused()
    {
        var email = Email();
        var requestId = await IssueCodeAsync(email);
        await using var other = database.NewContext();
        var role = await other.Roles.AsNoTracking().SingleAsync(r => r.Name == "User");
        await using var transaction = await other.Database.BeginTransactionAsync();
        var google = new _Identity(email, "hashed:random", role.Id, "1", DateTime.UtcNow);
        google.ConfirmEmail(DateTime.UtcNow);
        other.Identities.Add(google);
        await other.SaveChangesAsync();

        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(Code(email, requestId), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        await transaction.CommitAsync();

        await Assert.ThrowsAsync<InvalidSignInCodeException>(() => claiming);
        Assert.Equal(google.Id, Assert.Single(await AccountsAsync(email)).Id);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    // --- a failed write or commit leaves nothing behind and the same ticket still works (D8) ---

    public static TheoryData<string, string, bool> FailedWrites
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var method in new[] { "code", "link" })
            foreach (var failure in new[] { "write", "commit" })
            foreach (var takeover in new[] { false, true })
            {
                data.Add(method, failure, takeover);
            }

            return data;
        }
    }

    [PostgresTheory]
    [MemberData(nameof(FailedWrites))]
    public async Task A_failed_account_write_or_commit_creates_nothing_and_the_same_ticket_then_works(string method, string failure, bool takeover)
    {
        var email = takeover ? await AddAccountAsync() : Email();
        var requestId = Guid.Empty;
        byte[] secret = [];
        if (method == "code") requestId = await IssueCodeAsync(email);
        else secret = await IssueLinkAsync(email);
        var request = method == "code" ? Code(email, requestId) : Link(secret);
        var before = (await AccountsAsync(email)).SingleOrDefault();
        long outboxBefore;
        await using (var count = database.NewContext())
        {
            outboxBefore = await count.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().LongCountAsync();
        }

        Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor fault = failure == "write" ? new WriteFault() : new CommitFault();
        await using (var broken = new Rig(database, null, fault))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => broken.SignUp.ActivateAsync(request, default));
        }

        var after = (await AccountsAsync(email)).SingleOrDefault();
        Assert.Equal(before?.Id, after?.Id);
        Assert.Equal((before?.Password, before?.AccessStamp, before?.EmailConfirmedAt), (after?.Password, after?.AccessStamp, after?.EmailConfirmedAt));
        Assert.Null((await TicketAsync(email)).ConsumedAt);
        await using (var count = database.NewContext())
        {
            Assert.Equal(outboxBefore, await count.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().LongCountAsync());
        }

        await using var retry = new Rig(database);
        var result = await retry.SignUp.ActivateAsync(request, default);

        Assert.Equal(!takeover, result.Created);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.True(account.IsEmailConfirmed);
        Assert.NotNull((await TicketAsync(email)).ConsumedAt);
    }

    // --- collisions with every other writer of the account row, both orders, by code and by link (D7, D3) ---

    private async Task<MailboxSignUpRequest> ClaimAsync(string method, string email) =>
        method == "code" ? Code(email, await IssueCodeAsync(email)) : Link(await IssueLinkAsync(email));

    public static TheoryData<string> Methods => ["code", "link"];

    private async Task<(Guid Id, Guid Stamp)> RowAsync(string email)
    {
        await using var read = database.NewContext();
        var user = await read.Identities.AsNoTracking().SingleAsync(u => u.Email == email);
        return (user.Id, user.AccessStamp);
    }

    private ResetPasswordHandler ResetFor(PostgresRequest reset, IActionTokensClient tokens) =>
        new(tokens, new PostgresAccountRepository(reset.Db), reset.Actions, new FakePasswordManager(),
            new UnitOfWork(reset.Db), reset.BrowserScope, reset.TwoFactor, reset.Throttle);

    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_reset_with_an_older_link_that_starts_while_the_takeover_commits_is_refused_by_either_method(string method)
    {
        var email = await AddAccountAsync();
        var (userId, oldStamp) = await RowAsync(email);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "old")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "old")] = oldStamp;
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await claim.Gate.Reached;

        await using var reset = database.NewRequest();
        var resetting = ResetFor(reset, tokens).HandleAsync(new ResetPassword("old", "attacker-password"), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(resetting.IsCompleted);
        release();

        await claiming;
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => resetting);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.NotEqual("hashed:attacker-password", account.Password);
        Assert.True(account.IsEmailConfirmed);
        Assert.NotEqual(oldStamp, account.AccessStamp);
    }

    /// <summary>The reset of an account that was confirmed meanwhile commits first; a takeover by code or link then finds a confirmed account.</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_takeover_that_starts_while_a_reset_commits_is_refused_by_either_method(string method)
    {
        var email = await AddAccountAsync(confirmed: true);
        var (userId, stamp) = await RowAsync(email);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "t")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "t")] = stamp;
        await using var reset = database.NewRequest();
        var release = reset.Gate.Hold();
        var resetting = ResetFor(reset, tokens).HandleAsync(new ResetPassword("t", "owner-password"), default);
        await reset.Gate.Reached;

        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        release();

        await resetting;
        await Assert.ThrowsAsync(method == "code" ? typeof(InvalidSignInCodeException) : typeof(InvalidAccountLinkException), () => claiming);
        Assert.Equal("hashed:owner-password", Assert.Single(await AccountsAsync(email)).Password);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_takeover_that_starts_while_an_administrator_confirms_is_refused_by_either_method(string method)
    {
        var email = await AddAccountAsync();
        var (userId, _) = await RowAsync(email);
        await using var admin = new Rig(database);
        var release = admin.Gate.Hold();
        var confirming = AdminConfirm(admin).HandleAsync(new ConfirmUserEmail(Guid.NewGuid(), userId), default);
        await admin.Gate.Reached;

        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        release();

        await confirming;
        await Assert.ThrowsAsync(method == "code" ? typeof(InvalidSignInCodeException) : typeof(InvalidAccountLinkException), () => claiming);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
        Assert.False(Assert.Single(await AccountsAsync(email)).HasPassword);
    }

    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task An_administrator_confirmation_that_starts_while_a_takeover_commits_changes_nothing_by_either_method(string method)
    {
        var email = await AddAccountAsync();
        var (userId, _) = await RowAsync(email);
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await claim.Gate.Reached;

        await using var admin = new Rig(database);
        var confirming = AdminConfirm(admin).HandleAsync(new ConfirmUserEmail(Guid.NewGuid(), userId), default);
        await database.WaitUntilBlockedAsync();
        release();

        await claiming;
        await confirming;
        var account = Assert.Single(await AccountsAsync(email));
        Assert.NotEqual("hashed:typed-by-someone-else", account.Password);
        Assert.True(account.IsEmailConfirmed);
        Assert.NotNull((await TicketAsync(email)).ConsumedAt);
    }

    /// <summary>One ticket per address: the link issued last replaces the code, and the code issued last replaces the link.</summary>
    [PostgresFact]
    public async Task A_link_and_a_code_for_one_address_replace_each_other_and_only_the_last_works()
    {
        var email = Email();
        var oldCode = await IssueCodeAsync(email);
        var secret = await IssueLinkAsync(email);

        await using (var one = new Rig(database))
        {
            await Assert.ThrowsAsync<InvalidSignInCodeException>(() => one.SignUp.ActivateAsync(Code(email, oldCode), default));
        }

        var newCode = await IssueCodeAsync(email);
        await using (var two = new Rig(database))
        {
            await Assert.ThrowsAsync<InvalidAccountLinkException>(() => two.SignUp.ActivateAsync(Link(secret), default));
            Assert.Empty(await AccountsAsync(email));
            Assert.True((await two.SignUp.ActivateAsync(Code(email, newCode), default)).Created);
        }

        Assert.Single(await AccountsAsync(email));
    }

    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_takeover_that_starts_while_the_account_is_being_deleted_is_refused(string method)
    {
        var email = await AddAccountAsync();
        await using var deleting = database.NewContext();
        await using var transaction = await deleting.Database.BeginTransactionAsync();
        await deleting.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Identities" SET "DeletedAt" = {DateTime.UtcNow}, "AccessStamp" = {Guid.NewGuid()} WHERE "Email" = {email}""");

        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        await transaction.CommitAsync();

        await Assert.ThrowsAsync(method == "code" ? typeof(InvalidSignInCodeException) : typeof(InvalidAccountLinkException), () => claiming);
        Assert.False(Assert.Single(await AccountsAsync(email)).IsEmailConfirmed);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    /// <summary>Deletion or blocking that arrives after the takeover started waits for it and then applies: nothing is lost either way.</summary>
    [PostgresTheory]
    [InlineData("code", "block")]
    [InlineData("link", "block")]
    [InlineData("code", "delete")]
    [InlineData("link", "delete")]
    public async Task A_block_or_deletion_that_starts_while_a_takeover_commits_waits_and_then_applies(string method, string change)
    {
        var email = await AddAccountAsync();
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await claim.Gate.Reached;

        await using var other = database.NewContext();
        var applying = change == "block"
            ? other.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "Identities" SET "BlockedAt" = {DateTime.UtcNow} WHERE "Email" = {email}""")
            : other.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "Identities" SET "DeletedAt" = {DateTime.UtcNow} WHERE "Email" = {email}""");
        await database.WaitUntilBlockedAsync();
        Assert.False(applying.IsCompleted);
        release();

        await claiming;
        Assert.Equal(1, await applying);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.True(account.IsEmailConfirmed);
        Assert.Equal(change == "block" ? (true, false) : (false, true), (account.BlockedAt is not null, account.DeletedAt is not null));
    }

    /// <summary>Google sign-in confirmed the address first: the takeover is refused. Google arriving second waits and then links.</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task Google_sign_in_confirming_the_address_first_refuses_the_takeover(string method)
    {
        var email = await AddAccountAsync();
        await using var google = database.NewContext();
        await using var transaction = await google.Database.BeginTransactionAsync();
        await google.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Identities" SET "EmailConfirmedAt" = {DateTime.UtcNow}, "GoogleSubject" = {"google-" + Guid.NewGuid():N}, "AccessStamp" = {Guid.NewGuid()} WHERE "Email" = {email}""");

        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted);
        await transaction.CommitAsync();

        await Assert.ThrowsAsync(method == "code" ? typeof(InvalidSignInCodeException) : typeof(InvalidAccountLinkException), () => claiming);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.NotNull(account.GoogleSubject);
        Assert.Equal("hashed:typed-by-someone-else", account.Password);
    }

    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task Google_linking_that_starts_while_a_takeover_commits_waits_and_keeps_both_changes(string method)
    {
        var email = await AddAccountAsync();
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await claim.Gate.Reached;

        await using var google = database.NewContext();
        var linking = google.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Identities" SET "GoogleSubject" = {"google-" + Guid.NewGuid():N} WHERE "Email" = {email}""");
        await database.WaitUntilBlockedAsync();
        Assert.False(linking.IsCompleted);
        release();

        await claiming;
        await linking;
        var account = Assert.Single(await AccountsAsync(email));
        Assert.True(account.IsEmailConfirmed);
        Assert.NotNull(account.GoogleSubject);
    }

    /// <summary>Another account confirms a change of its address to this address while the takeover commits: the unique index refuses it.</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task An_address_change_of_another_account_to_this_address_is_refused_while_the_takeover_commits(string method)
    {
        var email = await AddAccountAsync();
        var other = await AddAccountAsync(confirmed: true);
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await claim.Gate.Reached;

        await using var change = database.NewContext();
        var changing = change.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "Identities" SET "Email" = {email} WHERE "Email" = {other}""");
        await database.WaitUntilBlockedAsync();
        Assert.False(changing.IsCompleted);
        release();

        await claiming;
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => changing);
        Assert.True(Assert.Single(await AccountsAsync(email)).IsEmailConfirmed);
        Assert.Single(await AccountsAsync(other));
    }

    /// <summary>An account that has been unconfirmed for a long time is taken over by a code like a fresh one.</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task An_old_unconfirmed_account_is_taken_over_by_either_method(string method)
    {
        var email = await AddAccountAsync();
        await using (var age = database.NewContext())
        {
            await age.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE "Identities" SET "CreatedAt" = {DateTime.UtcNow.AddDays(-400)} WHERE "Email" = {email}""");
        }

        var (userId, oldStamp) = await RowAsync(email);
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);

        var result = await claim.SignUp.ActivateAsync(request, default);

        Assert.False(result.Created);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.Equal(userId, account.Id);
        Assert.True(account.IsEmailConfirmed);
        Assert.NotEqual(oldStamp, account.AccessStamp);
        Assert.NotEqual("hashed:typed-by-someone-else", account.Password);
    }

    // --- the administrator's confirmation after a successful check of the reset link, and the real Google sign-in (D7) ---

    /// <summary>The reset link passed its check for the account's current stamp; the administrator confirms the address meanwhile.</summary>
    [PostgresFact]
    public async Task A_reset_that_passed_its_check_and_starts_while_an_administrator_confirms_is_refused()
    {
        var email = await AddAccountAsync();
        var (userId, stamp) = await RowAsync(email);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "t")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "t")] = stamp;
        await using var admin = new Rig(database);
        var release = admin.Gate.Hold();
        var confirming = AdminConfirm(admin).HandleAsync(new ConfirmUserEmail(Guid.NewGuid(), userId), default);
        await admin.Gate.Reached;

        await using var reset = database.NewRequest();
        var resetting = ResetFor(reset, tokens).HandleAsync(new ResetPassword("t", "attacker-password"), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(resetting.IsCompleted, "the reset waits for the confirmation that holds the account row");
        release();

        await confirming;
        await Assert.ThrowsAsync<InvalidAccountLinkException>(() => resetting);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.True(account.IsEmailConfirmed);
        Assert.False(account.HasPassword);
        Assert.NotEqual("hashed:attacker-password", account.Password);
        Assert.True(tokens.Valid.ContainsKey((ActionTokenPurpose.PasswordReset, "t")), "the refused reset does not spend the link");
    }

    /// <summary>The reset of a confirmed account is committing; the administrator's confirmation that starts meanwhile changes nothing.</summary>
    [PostgresFact]
    public async Task An_administrator_confirmation_that_starts_while_a_reset_commits_changes_nothing()
    {
        var email = await AddAccountAsync(confirmed: true);
        var (userId, stamp) = await RowAsync(email);
        var tokens = new FakeActionTokensClient();
        tokens.Valid[(ActionTokenPurpose.PasswordReset, "t")] = userId;
        tokens.Stamps[(ActionTokenPurpose.PasswordReset, "t")] = stamp;
        await using var reset = database.NewRequest();
        var release = reset.Gate.Hold();
        var resetting = ResetFor(reset, tokens).HandleAsync(new ResetPassword("t", "owner-password"), default);
        await reset.Gate.Reached;

        await using var admin = new Rig(database);
        var confirming = AdminConfirm(admin).HandleAsync(new ConfirmUserEmail(Guid.NewGuid(), userId), default);
        await database.WaitUntilBlockedAsync();
        Assert.False(confirming.IsCompleted);
        release();

        await resetting;
        await confirming;
        var account = Assert.Single(await AccountsAsync(email));
        Assert.Equal(("hashed:owner-password", true), (account.Password, account.HasPassword));
    }

    private (GoogleAccountSignIn SignIn, SessionKit Kit) RealGoogle(IdentityDbContext db)
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        time.SetUtcNow(DateTimeOffset.UtcNow);
        var kit = new SessionKit(new FakeUserRepository(), time);
        var signIn = new GoogleAccountSignIn(new PostgresGoogleAccountRepository(db), new PostgresUserIdentityRepository(db),
            new PostgresRoleRepository(db), new PostgresGoogleLinkRepository(db), new FakePasswordManager(), new FakeRequestLanguage(), Options.Create(new TermsConfiguration()),
            kit.Flow, TimeProvider.System);
        return (signIn, kit);
    }

    /// <summary>
    /// Waits for the real Google flow after it created the account. The session fake does not know accounts created in the database,
    /// so it may refuse the session start that follows the commit; the committed account is what the tests check.
    /// </summary>
    private static async Task CreatedAccountAsync(Task<GoogleSignInResult> signingIn)
    {
        try
        {
            Assert.True((await signingIn).Success);
        }
        catch (AccountChangedException)
        {
        }
    }

    private static GoogleProfile GoogleOf(string email) => new($"google-{Guid.NewGuid():N}", email);

    /// <summary>The real Google sign-in creates the account for a new address and commits first; the sign-up from the mailbox then finds it.</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_real_google_sign_in_that_creates_the_address_first_refuses_the_sign_up_from_the_mailbox(string method)
    {
        var email = Email();
        var request = await ClaimAsync(method, email);
        var gate = new CommitGate();
        await using var googleDb = database.NewContext(gate);
        var (google, _) = RealGoogle(googleDb);
        var release = gate.Hold();
        var signingIn = google.CompleteAsync(GoogleOf(email), null, acceptTerms: true, default);
        await gate.Reached;

        await using var claim = new Rig(database);
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await database.WaitUntilBlockedAsync();
        Assert.False(claiming.IsCompleted, "the sign-up waits on the unique index of the address Google is creating");
        release();

        await CreatedAccountAsync(signingIn);
        await Assert.ThrowsAsync(method == "code" ? typeof(InvalidSignInCodeException) : typeof(InvalidAccountLinkException), () => claiming);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.NotNull(account.GoogleSubject);
        Assert.True(account.IsEmailConfirmed);
        Assert.Null((await TicketAsync(email)).ConsumedAt);
    }

    /// <summary>The sign-up from the mailbox is creating the address; the real Google sign-in for it waits, finds the address taken and fails.</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_real_google_sign_in_that_starts_while_the_sign_up_from_the_mailbox_commits_is_refused(string method)
    {
        var email = Email();
        var request = await ClaimAsync(method, email);
        await using var claim = new Rig(database);
        var release = claim.Gate.Hold();
        var claiming = claim.SignUp.ActivateAsync(request, default);
        await claim.Gate.Reached;

        await using var googleDb = database.NewContext();
        var (google, kit) = RealGoogle(googleDb);
        var signingIn = google.CompleteAsync(GoogleOf(email), null, acceptTerms: true, default);
        await database.WaitUntilBlockedAsync();
        Assert.False(signingIn.IsCompleted);
        release();

        await claiming;
        Assert.False((await signingIn).Success);
        Assert.Null(kit.Cookies.RefreshToken);
        var account = Assert.Single(await AccountsAsync(email));
        Assert.Null(account.GoogleSubject);
        Assert.True(account.IsEmailConfirmed);
    }

    /// <summary>Google never confirms or takes an unconfirmed account (it needs an explicit link from a signed-in, confirmed user).</summary>
    [PostgresTheory]
    [MemberData(nameof(Methods))]
    public async Task A_real_google_sign_in_does_not_touch_an_unconfirmed_account_and_the_sign_up_still_works(string method)
    {
        var email = await AddAccountAsync();
        var before = Assert.Single(await AccountsAsync(email));
        await using var googleDb = database.NewContext();
        var (google, kit) = RealGoogle(googleDb);

        Assert.False((await google.CompleteAsync(GoogleOf(email), null, acceptTerms: true, default)).Success);

        Assert.Null(kit.Cookies.RefreshToken);
        var after = Assert.Single(await AccountsAsync(email));
        Assert.Equal((before.GoogleSubject, before.EmailConfirmedAt, before.Password, before.AccessStamp),
            (after.GoogleSubject, after.EmailConfirmedAt, after.Password, after.AccessStamp));
        await using var claim = new Rig(database);
        Assert.False((await claim.SignUp.ActivateAsync(await ClaimAsync(method, email), default)).Created);
        Assert.True(Assert.Single(await AccountsAsync(email)).IsEmailConfirmed);
    }

    // --- cross-use of reset and registration links (D4) ---

    /// <summary>
    /// Account A (confirmed, two live sessions, a live reset token R) and address B (no account, a live registration link L), all
    /// synthetic and new for each run. The reset token comes from the real ActionTokens handlers, the registration link from the real issuer.
    /// </summary>
    private sealed record CrossUse(Guid UserId, string EmailA, string EmailB, TestDevice Victim, TestDevice Keeper, string RowA,
        SignUpTicket TicketB, string Reset, string Link, RealActionTokensClient Tokens);

    private async Task<CrossUse> CrossUseAsync()
    {
        var (userId, victim, keeper) = await database.TwoDevicesAsync();
        string emailA;
        Guid stamp;
        await using (var db = database.NewContext())
        {
            var user = await db.Identities.SingleAsync(u => u.Id == userId);
            user.ConfirmEmail(DateTime.UtcNow);
            await db.SaveChangesAsync();
            (emailA, stamp) = (user.Email, user.AccessStamp);
        }

        var tokens = new RealActionTokensClient();
        var issued = await tokens.IssueAsync(ActionTokenPurpose.PasswordReset, userId, Guid.NewGuid(), stamp, default);
        var reset = Assert.IsType<IssuedActionToken>(issued).Token;
        Assert.True(SignUpTicketSecrets.IsLinkToken(reset), "the reset token must pass the registration format check");

        var emailB = Email();
        var requestId = Guid.NewGuid();
        string link;
        await using (var db = database.NewContext())
        {
            var tickets = new PostgresSignUpTicketRepository(db);
            await tickets.TryIssueAsync(emailB, requestId, SignUpMethod.Link, "pl", DateTime.UtcNow, TimeSpan.FromMinutes(30), TimeSpan.Zero, default);
            var secrets = new SignUpTicketSecrets(tickets, new FakeSignInCodeKeys(), TimeProvider.System, Options.Create(Unlimited));
            var issuer = new IssueSignUpLinkHandler(secrets, new PostgresAccountRepository(db), new UnitOfWork(db), RegistrationLinks,
                LinkEnabled, TimeProvider.System);
            var delivery = Assert.IsType<SignUpLinkDelivery>(await issuer.HandleAsync(new IssueSignUpLink(requestId), default));
            link = new Uri(delivery.Url).Fragment["#token=".Length..];
        }

        return new CrossUse(userId, emailA, emailB, victim, keeper, (await AccountRowAsync(emailA))!, await TicketAsync(emailB), reset, link, tokens);
    }

    private async Task AssertCrossUseUntouchedAsync(CrossUse s)
    {
        // A: the whole row (password, stamp, confirmation, terms) is the same, and both devices still work.
        Assert.Equal(s.RowA, await AccountRowAsync(s.EmailA));
        foreach (var device in new[] { s.Victim, s.Keeper })
        {
            Assert.False(await database.SessionRevokedAsync(device.SessionId));
            Assert.Equal(1, await database.ActiveTokensAsync(device.SessionId));
        }

        // B: still no account, and the ticket is the one that was issued.
        Assert.Empty(await AccountsAsync(s.EmailB));
        var ticket = await TicketAsync(s.EmailB);
        Assert.Equal(s.TicketB.RequestId, ticket.RequestId);
        Assert.Equal(Convert.ToHexString(s.TicketB.SecretHash!), Convert.ToHexString(ticket.SecretHash!));
        Assert.Equal(s.TicketB.ExpiresAt, ticket.ExpiresAt);
        Assert.Null(ticket.ConsumedAt);

        // R: not spent and not revoked.
        var token = Assert.Single(s.Tokens.Store.Tokens);
        Assert.Equal((0, null), (token.UseCount, token.RevokedAt));
    }

    [PostgresFact]
    public async Task A_registration_link_is_refused_by_the_password_reset()
    {
        var s = await CrossUseAsync();

        await using (var reset = database.NewRequest())
        {
            await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
                ResetFor(reset, s.Tokens).HandleAsync(new ResetPassword(s.Link, "attacker-password9"), default));
        }

        // The refusal came from the token lookup of ActionTokens: one check, refused, nothing consumed.
        Assert.Equal([(ActionTokenPurpose.PasswordReset, true)], s.Tokens.Checks);
        Assert.Empty(s.Tokens.Consumes);
        await AssertCrossUseUntouchedAsync(s);

        // The link still works for the registration.
        await using var claim = new Rig(database);
        var complete = new CompleteSignUpHandler(claim.SignUp, new FakePasswordManager(), new FakeRequestClient(), LinkEnabled,
            Options.Create(new TermsConfiguration()));
        await complete.HandleAsync(new CompleteSignUp(s.Link, "chosen-password9", true, "2026-12-07"), default);
        Assert.True(Assert.Single(await AccountsAsync(s.EmailB)).IsEmailConfirmed);
    }

    [PostgresFact]
    public async Task A_reset_link_is_refused_by_the_registration()
    {
        var s = await CrossUseAsync();

        await using (var claim = new Rig(database))
        {
            var complete = new CompleteSignUpHandler(claim.SignUp, new FakePasswordManager(), new FakeRequestClient(), LinkEnabled,
                Options.Create(new TermsConfiguration()));
            await Assert.ThrowsAsync<InvalidAccountLinkException>(() =>
                complete.HandleAsync(new CompleteSignUp(s.Reset, "chosen-password9", true, "2026-12-07"), default));
        }

        // The reset token has the format of a registration link (checked in the setup), so the refusal came from the ticket lookup;
        // the registration never asks ActionTokens.
        Assert.Equal(0, s.Tokens.Calls);
        await AssertCrossUseUntouchedAsync(s);

        // The reset link still works for the reset.
        await using var reset = database.NewRequest();
        await ResetFor(reset, s.Tokens).HandleAsync(new ResetPassword(s.Reset, "new-password-9"), default);
        Assert.Equal("hashed:new-password-9", await database.PasswordAsync(s.UserId));
        Assert.Equal([(ActionTokenPurpose.PasswordReset, false)], s.Tokens.Consumes);
    }
}

internal sealed class WriteFault : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
{
    public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
        Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("the account write failed (test fault)");
}

internal sealed class CommitFault : Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
{
    public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult> TransactionCommittingAsync(
        System.Data.Common.DbTransaction transaction, Microsoft.EntityFrameworkCore.Diagnostics.TransactionEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult result, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("the commit failed (test fault)");
}
