using ActionTokens.Contracts;
using Identity.Application.Account;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Queries.SignIn;
using Identity.Application.Security;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Repositories;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shared.Core.Exceptions;
using Xunit;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// KON-01 section 4 (the one-time reset): an account whose stored hash is not in the current format gets the answer, the counter and the
/// statements of any wrong password, whatever the password it sends, and recovers access with the existing reset by e-mail.
/// Real PostgreSQL, the real password manager (one counting hasher), synthetic data only.
/// </summary>
public sealed class OldPasswordFormatTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string Password = "Synthetic-Pass-1!";
    private static readonly string[] OldKinds = ["identityV2", "v3sha256", "unreadable"];

    public static TheoryData<string> Kinds() => [.. OldKinds];

    private static string Email() => $"old-{Guid.NewGuid():N}@example.com";

    private static string OldHash(string kind) => kind switch
    {
        "identityV2" => new PasswordHasher<_Identity>(Microsoft.Extensions.Options.Options.Create(
            new PasswordHasherOptions { CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2 })).HashPassword(null!, Password),
        "v3sha256" => PasswordManagerCostTests.V3Sha256(Password),
        _ => "not-a-hash-%%%",
    };

    private async Task<Guid> SeedAsync(string email, string hash, Action<_Identity>? more = null)
    {
        var now = DateTime.UtcNow;
        await using var db = database.NewContext();
        var role = (await db.Roles.AsNoTracking().SingleAsync(r => r.Name == "User")).Id;
        var account = new _Identity(email, hash, role, "1", now);
        account.ConfirmEmail(now);
        more?.Invoke(account);
        db.Identities.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static (PasswordManager Manager, CountingHasher Hasher) Real()
    {
        var hasher = new CountingHasher(PasswordManager.CurrentHasher());
        return (new PasswordManager(hasher), hasher);
    }

    private async Task<int> ReservationsAsync(string email)
    {
        await using var db = database.NewContext();
        return (await db.SignInAttempts.AsNoTracking().Where(a => a.Key == email).ToListAsync()).Sum(r => r.Reservations.Length);
    }

    private async Task<(string Answer, string[] Statements, int Derivations, int Reservations)> SignInAsync(
        string email, string password)
    {
        var (manager, hasher) = Real();
        var recorder = new SqlRecorder();
        await using var set = new SignInSet(database.ConnectionString, false, manager, null, recorder);
        var before = await ReservationsAsync(email);
        recorder.Clear();
        string answer;
        try
        {
            await set.Password.HandleAsync(new SignIn(email, password), default);
            answer = "signed-in";
        }
        catch (CustomException e)
        {
            answer = e.Code;
        }

        var statements = recorder.Take();
        return (answer, statements, hasher.Verifications, await ReservationsAsync(email) - before);
    }

    [PostgresTheory]
    [MemberData(nameof(Kinds))]
    public async Task The_right_password_on_an_old_hash_gets_the_answer_the_reservation_and_the_statements_of_a_wrong_one(string kind)
    {
        var old = Email();
        var current = Email();
        var seeded = OldHash(kind);
        await SeedAsync(old, seeded);
        await SeedAsync(current, Real().Manager.Secure(Password));

        var rightOnOld = await SignInAsync(old, Password);
        var wrongOnOld = await SignInAsync(old, "wrong-" + Password);
        var wrongOnCurrent = await SignInAsync(current, "wrong-" + Password);

        Assert.Equal("InvalidCredentials", wrongOnCurrent.Answer);
        Assert.Equal(wrongOnCurrent.Answer, rightOnOld.Answer);
        Assert.Equal(wrongOnCurrent.Answer, wrongOnOld.Answer);
        Assert.Equal([1, 1, 1], [rightOnOld.Derivations, wrongOnOld.Derivations, wrongOnCurrent.Derivations]);
        Assert.Equal([1, 1, 1], [rightOnOld.Reservations, wrongOnOld.Reservations, wrongOnCurrent.Reservations]);
        Assert.Equal(wrongOnCurrent.Statements, rightOnOld.Statements);
        Assert.Equal(wrongOnCurrent.Statements, wrongOnOld.Statements);
        // Nothing was rewritten and no mail was sent: the stored hash is still the old one.
        await using var db = database.NewContext();
        Assert.Equal(seeded, await db.Identities.AsNoTracking().Where(i => i.Email == old).Select(i => i.Password).SingleAsync());
    }

    [PostgresTheory]
    [MemberData(nameof(Kinds))]
    public async Task A_reset_by_e_mail_stores_the_current_format_and_the_account_signs_in_with_the_new_password(string kind)
    {
        var email = Email();
        var id = await SeedAsync(email, OldHash(kind));
        Assert.Equal("InvalidCredentials", (await SignInAsync(email, Password)).Answer);

        var (manager, _) = Real();
        await using (var set = new SignInSet(database.ConnectionString, false, manager))
        {
            Guid stamp;
            await using (var read = database.NewContext())
            {
                stamp = await read.Identities.AsNoTracking().Where(i => i.Id == id).Select(i => i.AccessStamp).SingleAsync();
            }

            var tokens = new FakeActionTokensClient();
            var key = (ActionTokenPurpose.PasswordReset, "reset-token");
            tokens.Valid[key] = id;
            tokens.Stamps[key] = stamp;
            var handler = new ResetPasswordHandler(tokens, set.Accounts, set.Actions, manager, new UnitOfWork(set.Db),
                new KnownBrowserScope(set.Cookies, new PostgresKnownBrowserRepository(set.Db), TimeProvider.System), set.TwoFactor, set.Throttle);
            await handler.HandleAsync(new ResetPassword("reset-token", "New-Synthetic-1!"), default);
        }

        var rightNew = await SignInAsync(email, "New-Synthetic-1!");
        Assert.Equal("signed-in", rightNew.Answer);
        Assert.Equal(1, rightNew.Derivations);
        await using var db = database.NewContext();
        var stored = await db.Identities.AsNoTracking().Where(i => i.Id == id).Select(i => i.Password).SingleAsync();
        Assert.Equal(PasswordVerification.Success, Real().Manager.Verify("New-Synthetic-1!", stored));
        // The old password does not work any more either.
        Assert.Equal("InvalidCredentials", (await SignInAsync(email, Password)).Answer);
    }

    [PostgresTheory]
    [MemberData(nameof(Kinds))]
    public async Task Changing_the_password_confirming_and_switching_off_two_step_refuse_an_old_hash_as_a_wrong_password(string kind)
    {
        var email = Email();
        var seeded = OldHash(kind);
        var id = await SeedAsync(email, seeded, a =>
        {
            a.LinkGoogle("google-" + Guid.NewGuid().ToString("N"), email);
            a.StartTwoFactorSetup("protected-secret", DateTime.UtcNow);
            a.EnableTwoFactor(1, [RecoveryCodes.Hash("ABCD-EFGH")], DateTime.UtcNow);
        });
        var (manager, hasher) = Real();
        await using var set = new SignInSet(database.ConnectionString, false, manager);
        var codes = new TwoFactorCodes(new FakeSecretProtector(), TimeProvider.System);
        var calls = new (string Name, Func<Task> Run)[]
        {
            ("change", () => new ChangePasswordHandler(set.Actions).HandleAsync(new ChangePassword(id, Password, "New-Synthetic-1!"), default)),
            ("confirm", () => new ConfirmReauthPasswordHandler(set.Actions, new ReauthProofs(new FakeReauthCookie(), set.Cookies, TimeProvider.System))
                .HandleAsync(new ConfirmReauthPassword(id, Password), default)),
            ("disable", () => new DisableTwoFactorHandler(set.Actions, codes).HandleAsync(new DisableTwoFactor(id, Password, "000000"), default)),
        };

        foreach (var (name, run) in calls)
        {
            var before = hasher.Verifications;
            await Assert.ThrowsAsync<InvalidPasswordException>(run);
            Assert.True(hasher.Verifications - before == 1, name);
        }

        await using var db = database.NewContext();
        var row = await db.Identities.AsNoTracking().SingleAsync(i => i.Id == id);
        Assert.NotNull(row.GoogleSubject);
        Assert.True(row.IsTwoFactorEnabled);
        Assert.Equal(seeded, row.Password);
    }
}
