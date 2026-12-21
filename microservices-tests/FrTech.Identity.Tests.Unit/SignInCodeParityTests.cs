using Identity.Application.Messages;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shared.Core.Exceptions;
using Xunit;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Counts the use of the code keys: one per attempt that found a usable code, never more.</summary>
internal sealed class CountingKeys : ISignInCodeKeys
{
    private readonly FakeSignInCodeKeys _inner = new();
    private int _unprotected;

    public int Unprotected => Volatile.Read(ref _unprotected);

    public string Protect(byte[] value) => _inner.Protect(value);

    public byte[]? Unprotect(string value)
    {
        Interlocked.Increment(ref _unprotected);
        return _inner.Unprotect(value);
    }
}

/// <summary>
/// KON-01 closing, commit B: with registration by code on, one combined statement and one comparison serve every state of an
/// address. The ticket of an address never takes the guesses of a confirmed account and the other way round; parallel wrong
/// guesses use exactly the allowed checks. Synthetic data on the local PostgreSQL.
/// </summary>
public sealed class SignInCodeParityTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static string Email() => $"par-{Guid.NewGuid():N}@example.com";
    private static readonly string Wrong = new('9', EmailSignInCodes.Length);

    private async Task<Guid> SeedAsync(string email, bool confirmed)
    {
        var now = DateTime.UtcNow;
        await using var db = database.NewContext();
        var role = (await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User")).Id;
        var account = new _Identity(email, "hashed:password", role, "1", now);
        if (confirmed) account.ConfirmEmail(now);
        db.Identities.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private SignInSet NewSet(params IInterceptor[] interceptors) => new(database.ConnectionString, true, null, null, interceptors);

    private async Task<int> SumAsync(string table, string key, object value)
    {
        await using var db = database.NewContext();
        return table == "SignInCodes"
            ? await db.Database.SqlQuery<int>($"""SELECT COALESCE(SUM("Attempts"), 0)::int AS "Value" FROM "SignInCodes" WHERE "UserId" = {(Guid)value}""").SingleAsync()
            : await db.Database.SqlQuery<int>($"""SELECT COALESCE(SUM("Attempts"), 0)::int AS "Value" FROM "SignUpTickets" WHERE "Email" = {(string)value}""").SingleAsync();
    }

    private async Task GuessAsync(SignInSet set, string email, int times)
    {
        for (var i = 0; i < times; i++)
        {
            try { await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, Wrong), default); }
            catch (CustomException) { }
        }
    }

    [PostgresFact]
    public async Task L1_a_leftover_ticket_does_not_take_the_guesses_of_a_confirmed_account()
    {
        var email = Email();
        await using (var issuing = NewSet()) Assert.NotNull(await issuing.MailedCodeAsync(email));
        Assert.Equal(0, await SumAsync("SignUpTickets", "Email", email));
        await SeedAsync(email, confirmed: true);

        await using var set = NewSet();
        await GuessAsync(set, email, 5);

        Assert.Equal(0, await SumAsync("SignUpTickets", "Email", email));
        await using var db = database.NewContext();
        var ticket = await new global::Identity.Infrastructure.DAL.Repositories.PostgresSignUpTicketRepository(db).GetAsync(email, default);
        Assert.NotNull(ticket);
        Assert.Null(ticket.ConsumedAt);
    }

    [PostgresFact]
    public async Task L2_the_code_of_an_account_that_is_not_confirmed_any_more_does_not_take_the_guesses_for_the_address()
    {
        var email = Email();
        var id = await SeedAsync(email, confirmed: true);
        await using (var issuing = NewSet()) Assert.NotNull(await issuing.MailedCodeAsync(email));
        await using (var db = database.NewContext())
        {
            await db.Database.ExecuteSqlAsync($"""UPDATE "Identities" SET "EmailConfirmedAt" = NULL WHERE "Id" = {id}""");
        }

        await using var set = NewSet();
        await GuessAsync(set, email, 5);

        Assert.Equal(0, await SumAsync("SignInCodes", "UserId", id));
    }

    [PostgresTheory]
    [InlineData("account", "999999")]
    [InlineData("account", "12")]
    [InlineData("ticket", "999999")]
    [InlineData("ticket", "abcdef")]
    [InlineData("none", "999999")]
    public async Task H1_one_use_of_the_keys_per_attempt_also_for_a_malformed_code(string kind, string code)
    {
        var email = Email();
        if (kind == "account") await SeedAsync(email, confirmed: true);
        if (kind != "none")
        {
            await using var issuing = NewSet();
            Assert.NotNull(await issuing.MailedCodeAsync(email));
        }

        var keys = new CountingKeys();
        SignInSet.Keys.Value = keys;
        try
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                await using var set = NewSet();
                var before = keys.Unprotected;
                await Assert.ThrowsAsync<InvalidSignInCodeException>(() => set.SignInCode.HandleAsync(new SignInWithEmailCode(email, code), default));
                Assert.Equal(kind == "none" ? 0 : 1, keys.Unprotected - before);
            }
        }
        finally
        {
            SignInSet.Keys.Value = null;
        }
    }

    [PostgresTheory]
    [InlineData("account")]
    [InlineData("ticket")]
    public async Task C1_fifty_parallel_wrong_guesses_with_the_flag_on_use_exactly_the_allowed_checks(string kind)
    {
        var email = Email();
        Guid? id = null;
        if (kind == "account") id = await SeedAsync(email, confirmed: true);
        await using (var issuing = NewSet()) Assert.NotNull(await issuing.MailedCodeAsync(email));

        int reservationsBefore;
        await using (var probe = database.NewContext())
        {
            reservationsBefore = (await probe.SignInAttempts.AsNoTracking().ToListAsync()).Sum(r => r.Reservations.Length);
        }

        var recorders = new[] { new SqlRecorder(), new SqlRecorder() };
        var barrier = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, 50).Select(n => Task.Run(async () =>
        {
            await using var set = NewSet(recorders[n % 2]);
            await barrier.Task;
            try
            {
                await set.SignInCode.HandleAsync(new SignInWithEmailCode(email, Wrong), default);
                return "signed-in";
            }
            catch (TooManySignInAttemptsException) { return "locked"; }
            catch (CustomException e) { return e.Code; }
        })).ToArray();
        barrier.SetResult();
        var answers = await Task.WhenAll(tasks);

        Assert.Equal(5, recorders.Sum(r => r.Verifications));
        Assert.Equal(46, answers.Count(a => a == "locked"));
        Assert.Equal(4, answers.Count(a => a is not "locked" and not "signed-in"));
        Assert.DoesNotContain("signed-in", answers);
        await using var db = database.NewContext();
        Assert.Equal(5, (await db.SignInAttempts.AsNoTracking().ToListAsync()).Sum(r => r.Reservations.Length) - reservationsBefore);
        Assert.Equal(5, kind == "account" ? await SumAsync("SignInCodes", "UserId", id!.Value) : await SumAsync("SignUpTickets", "Email", email));
    }
}
