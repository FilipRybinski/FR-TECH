using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// "Ticket without a secret, issue, issue again, use" (plan §1.2, §1.5; Security round 8, point 2 and 3) on a real PostgreSQL,
/// through the service Mailer's request will call. Component checks with test data; skipped without the local PostgreSQL.
/// </summary>
public sealed class SignUpTicketSecretsTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static string Email() => $"secrets-{Guid.NewGuid():N}@example.com";

    private (SignUpTicketSecrets Secrets, PostgresSignUpTicketRepository Tickets, FakeTimeProvider Time, global::Identity.Infrastructure.DAL.Context.IdentityDbContext Db) Rig()
    {
        var db = database.NewContext();
        var time = new FakeTimeProvider(new DateTimeOffset(DateTime.UtcNow, TimeSpan.Zero));
        var tickets = new PostgresSignUpTicketRepository(db);
        return (new SignUpTicketSecrets(tickets, new FakeSignInCodeKeys(), time, Options.Create(new SignUpLimitsConfiguration())),
            tickets, time, db);
    }

    [PostgresFact]
    public async Task A_code_ticket_has_no_code_until_issued_then_the_right_code_works_and_only_the_last_one()
    {
        var (secrets, tickets, time, db) = Rig();
        await using var _ = db;
        var email = Email();
        var request = Guid.NewGuid();
        var now = time.GetUtcNow().UtcDateTime;
        await tickets.TryIssueAsync(email, request, SignUpMethod.Code, "pl", now, TimeSpan.FromMinutes(10), TimeSpan.Zero, default);

        // No code yet: every guess fails, and none is counted.
        Assert.False(await secrets.CheckCodeAsync(email, request, "123456", default));
        Assert.Equal(0, (await tickets.GetAsync(email, default))!.Attempts);

        var first = await secrets.IssueCodeAsync(request, default);
        Assert.NotNull(first);
        Assert.Equal(new IssuedSignUpCode(email, "pl", first.Code), first);
        var stored = (await tickets.GetAsync(email, default))!;
        Assert.NotNull(stored.KeyProtected);
        Assert.DoesNotContain(first.Code, stored.KeyProtected);
        Assert.Equal(32, stored.CodeHash!.Length);

        var second = await secrets.IssueCodeAsync(request, default);
        Assert.NotNull(second);
        var wrong = second.Code == first.Code ? "000000" == first.Code ? "111111" : "000000" : first.Code;
        Assert.False(await secrets.CheckCodeAsync(email, request, wrong, default));
        Assert.True(await secrets.CheckCodeAsync(email, request, second.Code, default));
        Assert.Equal(2, (await tickets.GetAsync(email, default))!.Attempts);

        // The same code of another generation or address is not accepted: the HMAC is bound to the generation.
        Assert.False(await secrets.CheckCodeAsync(email, Guid.NewGuid(), second.Code, default));
        Assert.False(await secrets.CheckCodeAsync(Email(), request, second.Code, default));
    }

    [PostgresFact]
    public async Task A_code_is_not_issued_for_another_generation_a_used_ticket_or_a_link_ticket()
    {
        var (secrets, tickets, time, db) = Rig();
        await using var _ = db;
        var now = time.GetUtcNow().UtcDateTime;
        var email = Email();
        var request = Guid.NewGuid();
        await tickets.TryIssueAsync(email, request, SignUpMethod.Code, "en", now, TimeSpan.FromMinutes(10), TimeSpan.Zero, default);
        Assert.Null(await secrets.IssueCodeAsync(Guid.NewGuid(), default));

        var code = (await secrets.IssueCodeAsync(request, default))!;
        Assert.True(await tickets.TryConsumeAsync(email, request, SignUpMethod.Code, 5, now, default));
        Assert.Null(await secrets.IssueCodeAsync(request, default));
        Assert.False(await secrets.CheckCodeAsync(email, request, code.Code, default));

        var linkEmail = Email();
        var linkRequest = Guid.NewGuid();
        await tickets.TryIssueAsync(linkEmail, linkRequest, SignUpMethod.Link, "en", now, TimeSpan.FromMinutes(30), TimeSpan.Zero, default);
        Assert.Null(await secrets.IssueCodeAsync(linkRequest, default));
    }

    [PostgresFact]
    public async Task A_link_is_issued_on_request_only_its_hash_is_stored_and_the_last_issue_is_the_one_that_works()
    {
        var (secrets, tickets, time, db) = Rig();
        await using var _ = db;
        var now = time.GetUtcNow().UtcDateTime;
        var email = Email();
        var request = Guid.NewGuid();
        await tickets.TryIssueAsync(email, request, SignUpMethod.Link, "pl", now, TimeSpan.FromMinutes(30), TimeSpan.Zero, default);
        Assert.Null((await tickets.GetAsync(email, default))!.SecretHash);

        var first = (await secrets.IssueLinkAsync(request, default))!;
        var second = (await secrets.IssueLinkAsync(request, default))!;
        Assert.Equal(email, second.Email);
        Assert.Equal("pl", second.Language);
        Assert.NotEqual(first.Token, second.Token);
        Assert.Equal(43, second.Token.Length);

        var stored = (await tickets.GetAsync(email, default))!;
        Assert.Equal(SignUpTicketSecrets.LinkHash(second.Token), stored.SecretHash);
        Assert.Equal(now + SignUpTicketSecrets.LinkLifetime, stored.ExpiresAt, TimeSpan.FromSeconds(5));

        Assert.Null(await tickets.TryConsumeLinkAsync(SignUpTicketSecrets.LinkHash(first.Token), now, default));
        var claim = await tickets.TryConsumeLinkAsync(SignUpTicketSecrets.LinkHash(second.Token), now, default);
        Assert.Equal(email, claim!.Email);
        Assert.Null(await tickets.TryConsumeLinkAsync(SignUpTicketSecrets.LinkHash(second.Token), now, default));
        Assert.Null(await secrets.IssueLinkAsync(request, default));
    }

    [PostgresFact]
    public async Task A_link_is_not_issued_after_thirty_minutes()
    {
        var (secrets, tickets, time, db) = Rig();
        await using var _ = db;
        var now = time.GetUtcNow().UtcDateTime;
        var request = Guid.NewGuid();
        await tickets.TryIssueAsync(Email(), request, SignUpMethod.Link, "pl", now, TimeSpan.FromHours(2), TimeSpan.Zero, default);

        time.Advance(TimeSpan.FromMinutes(31));

        Assert.Null(await secrets.IssueLinkAsync(request, default));
    }
}
