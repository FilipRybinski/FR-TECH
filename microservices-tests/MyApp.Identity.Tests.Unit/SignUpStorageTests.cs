using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace MyApp.Identity.Tests.Unit;

/// <summary>
/// Registration tickets and limits on a real PostgreSQL (plan v6 proofs D6, D12, D13, D15, D25). Component checks with test
/// data only; the tests need the local PostgreSQL and are skipped without it.
/// </summary>
public sealed class SignUpStorageTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private static readonly byte[] Hash = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    private static string Email() => $"signup-{Guid.NewGuid():N}@example.com";
    private static string CounterKey() => $"test:{Guid.NewGuid():N}";
    private static byte[] NewSecret() => Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray();

    private static readonly string Key = "protected-key";

    private static void AssertSecret(byte[] hash, string key, SignUpCodeSecret? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(hash, actual.CodeHash);
        Assert.Equal(key, actual.KeyProtected);
    }

    /// <summary>The worker's step (a ticket without a code) and, when it was stored, Mailer's request for the code.</summary>
    private static async Task<SignUpTicketIssue> IssueCode(ISignUpTicketRepository repository, string email, Guid request, DateTime now)
    {
        var issue = await repository.TryIssueAsync(email, request, SignUpMethod.Code, "pl", now, Lifetime, Cooldown, default);
        if (issue == SignUpTicketIssue.Issued)
        {
            Assert.NotNull(await repository.TryIssueCodeAsync(request, Hash, Key, now, default));
        }

        return issue;
    }

    /// <summary>The worker's step and Mailer's request for the link, 5 seconds later.</summary>
    private static async Task<SignUpTicketIssue> IssueLink(ISignUpTicketRepository repository, string email, Guid request,
        byte[] secret, DateTime now, string language = "en")
    {
        var issue = await repository.TryIssueAsync(email, request, SignUpMethod.Link, language, now, Lifetime, Cooldown, default);
        if (issue == SignUpTicketIssue.Issued)
        {
            Assert.NotNull(await repository.TryIssueLinkAsync(request, secret, now.AddSeconds(5), TimeSpan.FromMinutes(30),
                TimeSpan.FromMinutes(60), default));
        }

        return issue;
    }

    // D12: N pass, N+1 fails; a new UTC day starts again.
    [PostgresFact]
    public async Task A_counter_passes_exactly_its_limit_and_starts_again_the_next_day()
    {
        await using var db = database.NewContext();
        var counters = new PostgresSignUpCounterRepository(db);
        var key = CounterKey();
        for (var i = 0; i < 10; i++)
        {
            Assert.True(await counters.TryReserveAsync(key, 10, Now, default), $"unit {i + 1}");
        }

        Assert.False(await counters.TryReserveAsync(key, 10, Now, default));
        Assert.False(await counters.TryReserveAsync(key, 10, Now.AddHours(11), default));
        Assert.Equal(10, (await db.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == key)).Count);

        var tomorrow = Now.Date.AddDays(1).AddMinutes(1);
        Assert.True(await counters.TryReserveAsync(key, 10, tomorrow, default));
        Assert.Equal(1, (await db.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == key)).Count);
        Assert.False(await counters.TryReserveAsync(key, 0, tomorrow, default));
    }

    // D13: 50 parallel requests for the last slots: exactly as many succeed as there are free slots.
    [PostgresFact]
    public async Task Parallel_requests_for_the_last_slots_get_exactly_the_free_slots()
    {
        var key = CounterKey();
        await using (var setup = database.NewContext())
        {
            var counters = new PostgresSignUpCounterRepository(setup);
            for (var i = 0; i < 95; i++)
            {
                Assert.True(await counters.TryReserveAsync(key, 100, Now, default));
            }
        }

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = Enumerable.Range(0, 50).Select(async _ =>
        {
            await using var db = database.NewContext();
            await ready.Task;
            return await new PostgresSignUpCounterRepository(db).TryReserveAsync(key, 100, Now, default);
        }).ToArray();
        ready.SetResult();

        var results = await Task.WhenAll(calls);
        Assert.Equal(5, results.Count(granted => granted));
        await using var read = database.NewContext();
        Assert.Equal(100, (await read.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == key)).Count);
    }

    // D25: the global counter at 298, 299 and 300 of 300.
    [PostgresTheory]
    [InlineData(298, 2)]
    [InlineData(299, 1)]
    [InlineData(300, 0)]
    public async Task The_global_counter_at_the_edge_grants_only_what_is_left(int already, int expectedGranted)
    {
        await using var db = database.NewContext();
        var key = CounterKey();
        var day = Now.Date;
        await db.Database.ExecuteSqlAsync(
            $"""INSERT INTO "SignUpCounters" ("Key", "WindowStartedAt", "Count") VALUES ({key}, {day}, {already})""");
        var counters = new PostgresSignUpCounterRepository(db);

        var granted = 0;
        for (var i = 0; i < 3; i++)
        {
            granted += await counters.TryReserveAsync(key, 300, Now, default) ? 1 : 0;
        }

        Assert.Equal(expectedGranted, granted);
        Assert.Equal(already + expectedGranted, (await db.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == key)).Count);
    }

    // D15: a repeated request is one unit of work; a rollback returns only its own writes.
    [PostgresFact]
    public async Task A_repeated_request_changes_nothing_and_a_rollback_returns_only_its_own_writes()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var counters = new PostgresSignUpCounterRepository(db);
        var email = Email();
        var request = Guid.NewGuid();
        var key = CounterKey();

        Assert.True(await counters.TryReserveAsync(key, 10, Now, default));
        Assert.Equal(SignUpTicketIssue.Issued, await IssueCode(tickets, email, request, Now));
        var first = await tickets.GetAsync(email, default);

        // The same message again, even long after the cooldown: nothing is replaced.
        Assert.Equal(SignUpTicketIssue.Repeated, await IssueCode(tickets, email, request, Now.AddMinutes(5)));
        var second = await tickets.GetAsync(email, default);
        Assert.Equal(first!.CreatedAt, second!.CreatedAt);
        Assert.Equal(first.ExpiresAt, second.ExpiresAt);

        var other = Email();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.True(await counters.TryReserveAsync(key, 10, Now, default));
            Assert.Equal(SignUpTicketIssue.Issued, await IssueCode(tickets, other, Guid.NewGuid(), Now));
            await transaction.RollbackAsync();
        }

        Assert.Equal(1, (await db.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == key)).Count);
        Assert.Null(await tickets.GetAsync(other, default));
        Assert.NotNull(await tickets.GetAsync(email, default));
    }

    // D6: the code of a ticket is refused for the wrong purpose, an older generation, a sixth guess and after expiry.
    [PostgresFact]
    public async Task A_code_works_only_for_its_own_current_unexpired_ticket_and_five_guesses()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var email = Email();
        var first = Guid.NewGuid();
        Assert.Equal(SignUpTicketIssue.Issued, await IssueCode(tickets, email, first, Now));

        // Another request inside the cooldown keeps the first ticket.
        Assert.Equal(SignUpTicketIssue.TooSoon, await IssueCode(tickets, email, Guid.NewGuid(), Now.AddSeconds(30)));
        Assert.Equal(first, (await tickets.GetAsync(email, default))!.RequestId);

        // After the cooldown a new generation replaces it and the older request no longer works.
        var second = Guid.NewGuid();
        Assert.Equal(SignUpTicketIssue.Issued, await IssueCode(tickets, email, second, Now.AddSeconds(61)));
        var later = Now.AddSeconds(62);
        Assert.Null(await tickets.TryReserveCodeAttemptAsync(email, first, later, 5, default));
        Assert.False(await tickets.TryConsumeAsync(email, first, SignUpMethod.Code, 5, later, default));

        // Wrong purpose: a code ticket cannot be used as a link, and a link ticket cannot be guessed as a code.
        Assert.False(await tickets.TryConsumeAsync(email, second, SignUpMethod.Link, 5, later, default));
        Assert.Null(await tickets.TryConsumeLinkAsync(Hash, later, default));

        // Five guesses, never a sixth, whatever their result.
        for (var i = 0; i < 5; i++)
        {
            AssertSecret(Hash, Key, await tickets.TryReserveCodeAttemptAsync(email, second, later, 5, default));
        }

        Assert.Null(await tickets.TryReserveCodeAttemptAsync(email, second, later, 5, default));
        Assert.Equal(5, (await tickets.GetAsync(email, default))!.Attempts);

        // Expired.
        var expiring = Email();
        var request = Guid.NewGuid();
        await IssueCode(tickets, expiring, request, Now);
        var after = Now + Lifetime + TimeSpan.FromSeconds(1);
        Assert.Null(await tickets.TryReserveCodeAttemptAsync(expiring, request, after, 5, default));
        Assert.False(await tickets.TryConsumeAsync(expiring, request, SignUpMethod.Code, 5, after, default));

        // Used once only.
        var once = Email();
        var onceRequest = Guid.NewGuid();
        await IssueCode(tickets, once, onceRequest, Now);
        Assert.True(await tickets.TryConsumeAsync(once, onceRequest, SignUpMethod.Code, 5, Now.AddSeconds(5), default));
        Assert.False(await tickets.TryConsumeAsync(once, onceRequest, SignUpMethod.Code, 5, Now.AddSeconds(6), default));
        Assert.Null(await tickets.TryReserveCodeAttemptAsync(once, onceRequest, Now.AddSeconds(6), 5, default));
    }

    [PostgresFact]
    public async Task A_link_ticket_is_used_once_by_its_secret_and_never_as_a_code()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var email = Email();
        var request = Guid.NewGuid();
        var secret = NewSecret();
        Assert.Equal(SignUpTicketIssue.Issued, await IssueLink(tickets, email, request, secret, Now));

        Assert.Null(await tickets.TryReserveCodeAttemptAsync(email, request, Now.AddSeconds(1), 5, default));
        Assert.Null(await tickets.TryConsumeLinkAsync(NewSecret(), Now.AddSeconds(1), default));
        var claim = await tickets.TryConsumeLinkAsync(secret, Now.AddSeconds(2), default);
        Assert.Equal(new SignUpLinkClaim(email, "en", request), claim);
        Assert.Null(await tickets.TryConsumeLinkAsync(secret, Now.AddSeconds(3), default));

        var expired = Email();
        var expiredSecret = NewSecret();
        await IssueLink(tickets, expired, Guid.NewGuid(), expiredSecret, Now, "pl");
        Assert.Null(await tickets.TryConsumeLinkAsync(expiredSecret, Now.AddSeconds(5) + TimeSpan.FromMinutes(60) + TimeSpan.FromSeconds(1), default));
    }

    [PostgresFact]
    public async Task Parallel_clicks_of_one_link_use_it_once()
    {
        var email = Email();
        var secret = NewSecret();
        await using (var setup = database.NewContext())
        {
            await IssueLink(new PostgresSignUpTicketRepository(setup), email, Guid.NewGuid(), secret, Now, "pl");
        }

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = Enumerable.Range(0, 30).Select(async _ =>
        {
            await using var db = database.NewContext();
            await ready.Task;
            return await new PostgresSignUpTicketRepository(db).TryConsumeLinkAsync(secret, Now.AddSeconds(5), default);
        }).ToArray();
        ready.SetResult();

        Assert.Single(await Task.WhenAll(calls), claim => claim is not null);
    }

    // Plan 1.2, 1.5: the worker stores a ticket without any secret; the code or link is made when Mailer asks.
    [PostgresFact]
    public async Task A_ticket_without_a_secret_cannot_be_used_until_it_is_issued_and_a_repeat_replaces_the_code()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var email = Email();
        var request = Guid.NewGuid();
        Assert.Equal(SignUpTicketIssue.Issued, await tickets.TryIssueAsync(email, request, SignUpMethod.Code, "pl", Now, Lifetime, Cooldown, default));

        var stored = (await tickets.GetAsync(email, default))!;
        Assert.Null(stored.CodeHash);
        Assert.Null(stored.KeyProtected);
        Assert.Null(stored.SecretHash);
        Assert.Null(await tickets.TryReserveCodeAttemptAsync(email, request, Now.AddSeconds(1), 5, default));
        Assert.False(await tickets.TryConsumeAsync(email, request, SignUpMethod.Code, 5, Now.AddSeconds(1), default));
        Assert.Equal(0, (await tickets.GetAsync(email, default))!.Attempts);

        // Another generation, a link ticket and a request that does not exist get no code.
        Assert.Null(await tickets.TryIssueCodeAsync(Guid.NewGuid(), Hash, Key, Now.AddSeconds(2), default));
        Assert.Null(await tickets.TryIssueLinkAsync(request, Hash, Now.AddSeconds(2), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60), default));

        Assert.Equal(new SignUpIssued(email, "pl"), await tickets.TryIssueCodeAsync(request, Hash, Key, Now.AddSeconds(3), default));
        stored = (await tickets.GetAsync(email, default))!;
        Assert.Equal(Hash, stored.CodeHash);
        Assert.Equal(Key, stored.KeyProtected);
        AssertSecret(Hash, Key, await tickets.TryReserveCodeAttemptAsync(email, request, Now.AddSeconds(4), 5, default));

        // A retry of Mailer replaces the code and keeps the guesses already counted.
        var other = Enumerable.Range(40, 32).Select(i => (byte)i).ToArray();
        Assert.NotNull(await tickets.TryIssueCodeAsync(request, other, "protected-two", Now.AddSeconds(5), default));
        AssertSecret(other, "protected-two", await tickets.TryReserveCodeAttemptAsync(email, request, Now.AddSeconds(6), 5, default));
        Assert.Equal(2, (await tickets.GetAsync(email, default))!.Attempts);

        // Used, expired: no more codes.
        Assert.True(await tickets.TryConsumeAsync(email, request, SignUpMethod.Code, 5, Now.AddSeconds(7), default));
        Assert.Null(await tickets.TryIssueCodeAsync(request, Hash, Key, Now.AddSeconds(8), default));
        var late = Email();
        var lateRequest = Guid.NewGuid();
        await tickets.TryIssueAsync(late, lateRequest, SignUpMethod.Code, "en", Now, Lifetime, Cooldown, default);
        Assert.Null(await tickets.TryIssueCodeAsync(lateRequest, Hash, Key, Now + Lifetime + TimeSpan.FromSeconds(1), default));
    }

    [PostgresFact]
    public async Task The_database_refuses_a_code_without_its_key_and_a_link_with_a_code()
    {
        await using var db = database.NewContext();
        var email = Email();
        var violation = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignUpTickets" ("Email", "RequestId", "Method", "Language", "CodeHash", "Attempts", "CreatedAt", "ExpiresAt")
            VALUES ({email}, {Guid.NewGuid()}, 'Code', 'pl', {Hash}, 0, now(), now())
            """));
        Assert.Contains("CK_SignUpTickets_Method_Material", violation.ToString());
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignUpTickets" ("Email", "RequestId", "Method", "Language", "CodeHash", "KeyProtected", "Attempts", "CreatedAt", "ExpiresAt")
            VALUES ({Email()}, {Guid.NewGuid()}, 'Link', 'pl', {Hash}, 'k', 0, now(), now())
            """));
    }

    [PostgresFact]
    public async Task A_link_is_issued_on_request_for_thirty_minutes_and_only_the_last_issue_works()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var email = Email();
        var request = Guid.NewGuid();
        var maxAge = TimeSpan.FromMinutes(30);
        var linkLifetime = TimeSpan.FromMinutes(60);
        Assert.Equal(SignUpTicketIssue.Issued,
            await tickets.TryIssueAsync(email, request, SignUpMethod.Link, "en", Now, maxAge, Cooldown, default));

        // Before Mailer asked there is no secret, so no link works.
        Assert.Null(await tickets.TryConsumeLinkAsync(NewSecret(), Now.AddSeconds(1), default));
        Assert.False(await tickets.TryConsumeAsync(email, request, SignUpMethod.Link, 5, Now.AddSeconds(1), default));

        var first = NewSecret();
        var second = NewSecret();
        var issuedAt = Now.AddMinutes(1);
        Assert.Equal(new SignUpIssued(email, "en"), await tickets.TryIssueLinkAsync(request, first, issuedAt, maxAge, linkLifetime, default));
        Assert.Equal(issuedAt + linkLifetime, (await tickets.GetAsync(email, default))!.ExpiresAt);

        // A retry of Mailer or a lost answer: the new secret replaces the old one.
        Assert.NotNull(await tickets.TryIssueLinkAsync(request, second, issuedAt.AddMinutes(1), maxAge, linkLifetime, default));
        Assert.Null(await tickets.TryConsumeLinkAsync(first, issuedAt.AddMinutes(2), default));
        Assert.Equal(request, (await tickets.TryConsumeLinkAsync(second, issuedAt.AddMinutes(2), default))!.RequestId);

        // A code ticket takes no link, a used link no new secret.
        Assert.Null(await tickets.TryIssueLinkAsync(request, NewSecret(), issuedAt.AddMinutes(3), maxAge, linkLifetime, default));
        var codeEmail = Email();
        var codeRequest = Guid.NewGuid();
        await tickets.TryIssueAsync(codeEmail, codeRequest, SignUpMethod.Code, "pl", Now, Lifetime, Cooldown, default);
        Assert.Null(await tickets.TryIssueLinkAsync(codeRequest, NewSecret(), Now.AddSeconds(2), maxAge, linkLifetime, default));

        // Older than 30 minutes (the ticket itself ended), the link is no longer made.
        var old = Email();
        var oldRequest = Guid.NewGuid();
        await tickets.TryIssueAsync(old, oldRequest, SignUpMethod.Link, "pl", Now, TimeSpan.FromHours(2), Cooldown, default);
        Assert.Null(await tickets.TryIssueLinkAsync(oldRequest, NewSecret(), Now + maxAge + TimeSpan.FromSeconds(1), maxAge, linkLifetime, default));
        Assert.NotNull(await tickets.TryIssueLinkAsync(oldRequest, NewSecret(), Now + maxAge - TimeSpan.FromSeconds(1), maxAge, linkLifetime, default));
    }

    // The fifth guess may be the right one: the guesses reserved can equal the limit when the ticket is used.
    [PostgresFact]
    public async Task The_fifth_guess_can_use_the_ticket_but_a_sixth_reservation_cannot_exist()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var email = Email();
        var request = Guid.NewGuid();
        await IssueCode(tickets, email, request, Now);
        for (var i = 0; i < 5; i++)
        {
            Assert.NotNull(await tickets.TryReserveCodeAttemptAsync(email, request, Now.AddSeconds(1), 5, default));
        }

        Assert.Null(await tickets.TryReserveCodeAttemptAsync(email, request, Now.AddSeconds(1), 5, default));
        Assert.True(await tickets.TryConsumeAsync(email, request, SignUpMethod.Code, 5, Now.AddSeconds(2), default));

        // More guesses than the limit (a lower limit than when they were counted) refuse the use.
        var email2 = Email();
        var request2 = Guid.NewGuid();
        await IssueCode(tickets, email2, request2, Now);
        for (var i = 0; i < 3; i++)
        {
            await tickets.TryReserveCodeAttemptAsync(email2, request2, Now.AddSeconds(1), 5, default);
        }

        Assert.False(await tickets.TryConsumeAsync(email2, request2, SignUpMethod.Code, 2, Now.AddSeconds(2), default));
        Assert.True(await tickets.TryConsumeAsync(email2, request2, SignUpMethod.Code, 3, Now.AddSeconds(2), default));
    }

    // Two instances with different clocks around midnight: the day of the counter never goes back.
    [PostgresFact]
    public async Task A_slow_clock_around_midnight_does_not_move_the_counter_back_a_day()
    {
        await using var db = database.NewContext();
        var counters = new PostgresSignUpCounterRepository(db);
        var key = CounterKey();
        var midnight = Now.Date.AddDays(1);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await counters.TryReserveAsync(key, 3, midnight.AddSeconds(1), default));
        }

        // The other instance still thinks it is the previous day: it adds to the same day, it neither resets nor reopens it.
        Assert.False(await counters.TryReserveAsync(key, 3, midnight.AddSeconds(-1), default));
        var row = await db.SignUpCounters.AsNoTracking().SingleAsync(c => c.Key == key);
        Assert.Equal(midnight, row.WindowStartedAt);
        Assert.Equal(3, row.Count);
        Assert.False(await counters.TryReserveAsync(key, 3, midnight.AddSeconds(2), default));
    }

    [PostgresFact]
    public async Task Clean_up_removes_old_tickets_and_counters_only()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var counters = new PostgresSignUpCounterRepository(db);
        var old = Email();
        var fresh = Email();
        await IssueCode(tickets, old, Guid.NewGuid(), Now.AddDays(-5));
        await IssueCode(tickets, fresh, Guid.NewGuid(), Now);
        var oldKey = CounterKey();
        var freshKey = CounterKey();
        await counters.TryReserveAsync(oldKey, 5, Now.AddDays(-5), default);
        await counters.TryReserveAsync(freshKey, 5, Now, default);

        await tickets.DeleteStaleAsync(Now.AddDays(-2), default);
        await counters.DeleteStaleAsync(Now.AddDays(-2), default);

        Assert.Null(await tickets.GetAsync(old, default));
        Assert.NotNull(await tickets.GetAsync(fresh, default));
        Assert.False(await db.SignUpCounters.AnyAsync(c => c.Key == oldKey));
        Assert.True(await db.SignUpCounters.AnyAsync(c => c.Key == freshKey));
    }

    [PostgresFact]
    public async Task T5_a_used_code_ticket_gives_no_secret_for_the_address_and_only_ConsumedAt_explains_it()
    {
        await using var db = database.NewContext();
        var tickets = new PostgresSignUpTicketRepository(db);
        var email = Email();
        var request = Guid.NewGuid();
        Assert.Equal(SignUpTicketIssue.Issued, await IssueCode(tickets, email, request, Now));

        // Positive control: the same call gives the secret of the generation while the ticket is unused.
        var secret = await tickets.TryReserveCombinedCodeAttemptAsync(Guid.Empty, Guid.Empty, email, Now, 5, 5, default);
        Assert.NotNull(secret);
        Assert.Equal(request, secret.RequestId);
        Assert.Equal(1, (await tickets.GetAsync(email, default))!.Attempts);

        Assert.True(await tickets.TryConsumeAsync(email, request, SignUpMethod.Code, 5, Now, default));

        Assert.Null(await tickets.TryReserveCombinedCodeAttemptAsync(Guid.Empty, Guid.Empty, email, Now, 5, 5, default));
        var after = (await tickets.GetAsync(email, default))!;
        Assert.Equal(1, after.Attempts);
        // Every other condition of the statement still holds, so only the use of the ticket can explain the refusal.
        Assert.NotNull(after.CodeHash);
        Assert.True(after.ExpiresAt > Now);
        Assert.True(after.Attempts < 5);
        Assert.NotNull(after.ConsumedAt);
    }
}

/// <summary>D22: the registration migration (and the one before it) with an account in the database.</summary>
public sealed class SignUpMigrationTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string Before = "20261215155232_ReserveSignInAttempts";
    private const string TicketsMigration = "20261215185747_AddSignUpTickets";
    private const string After = "20261215191508_IssueSignUpSecretsOnRequest";

    private static Task MigrateAsync(DbContext db, string target) =>
        db.GetInfrastructure().GetRequiredService<IMigrator>().MigrateAsync(target);

    private static Task<string> AccountsAsync(DbContext db) =>
        db.Database.SqlQueryRaw<string>("""
            SELECT coalesce(string_agg(concat_ws('|', "Id", "Email", "AccessStamp", "EmailConfirmedAt", "Password", "HasPassword", "AccessChangedAt"), ';' ORDER BY "Id"), '') AS "Value"
            FROM "Identities"
            """).SingleAsync();

    private static Task<int> TableCountAsync(DbContext db, string table) =>
        db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM information_schema.tables WHERE table_name = {table}""").SingleAsync();

    [PostgresFact]
    public async Task Up_down_up_keeps_accounts_and_their_stamps_unchanged()
    {
        await using var db = database.NewContext();
        var roleId = await db.Database.SqlQueryRaw<Guid>("""SELECT "Id" AS "Value" FROM "Roles" LIMIT 1""").FirstAsync();
        var user = new _Identity($"migration-{Guid.NewGuid():N}@example.com", "hash", roleId, "1", DateTime.UtcNow);
        db.Identities.Add(user);
        await db.SaveChangesAsync();
        var before = await AccountsAsync(db);
        Assert.Contains(user.AccessStamp.ToString(), before);

        await MigrateAsync(db, Before);
        Assert.Equal(0, await TableCountAsync(db, "SignUpTickets"));
        Assert.Equal(0, await TableCountAsync(db, "SignUpCounters"));
        Assert.Equal(before, await AccountsAsync(db));

        await MigrateAsync(db, TicketsMigration);
        Assert.Equal(1, await TableCountAsync(db, "SignUpTickets"));
        Assert.Equal(1, await TableCountAsync(db, "SignUpCounters"));
        Assert.Equal(before, await AccountsAsync(db));

        // A ticket of the old shape (made with its hash, no key) cannot be used by the new code: the migration drops it.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignUpTickets" ("Email", "RequestId", "Method", "Language", "CodeHash", "Attempts", "CreatedAt", "ExpiresAt")
            VALUES ('old-shape@example.com', {Guid.NewGuid()}, 'Code', 'pl', {Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()}, 0, now(), now() + interval '10 minutes')
            """);
        await MigrateAsync(db, After);
        Assert.Equal(0, await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "SignUpTickets" """).SingleAsync());
        Assert.Equal(before, await AccountsAsync(db));
        // A ticket without its secret (the new shape) is dropped when going back, where the old constraint cannot hold it.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignUpTickets" ("Email", "RequestId", "Method", "Language", "Attempts", "CreatedAt", "ExpiresAt")
            VALUES ('no-secret@example.com', {Guid.NewGuid()}, 'Link', 'pl', 0, now(), now() + interval '10 minutes')
            """);
        await MigrateAsync(db, TicketsMigration);
        Assert.Equal(before, await AccountsAsync(db));
        await MigrateAsync(db, After);
        Assert.Equal(before, await AccountsAsync(db));
        Assert.Equal(1, await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM information_schema.columns WHERE table_name = 'SignUpTickets' AND column_name = 'KeyProtected'""").SingleAsync());

        // The new columns have defaults, so an older version of the service can still write a request.
        await db.Database.ExecuteSqlAsync(
            $"""INSERT INTO "SignInCodeRequests" ("Id", "Email", "ExpiresAt") VALUES ({Guid.NewGuid()}, 'old@example.com', now())""");
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
            """SELECT count(*)::int AS "Value" FROM "SignInCodeRequests" WHERE "Admitted" = false AND "ForSignUp" = false AND "Language" IS NULL""").SingleAsync());
    }
}
