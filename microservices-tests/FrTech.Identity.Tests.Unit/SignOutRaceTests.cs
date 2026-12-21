using System.Data.Common;
using Identity.Application.Account;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// A device is signed out from the settings while that device renews its session, on a real PostgreSQL (the order of the
/// locks is what is tested, so no fakes of the database). Every test creates its own database on the server of
/// <c>FRTECH_TEST_POSTGRES</c> (default: the local stack, <c>127.0.0.1:5432</c>) and drops it. Without a reachable server
/// the tests are reported as skipped, never as passed.
/// </summary>
public sealed class SignOutRaceTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    /// <summary>
    /// The renewal has written its new refresh token and waits to commit; the sign-out starts in the meantime. It must wait
    /// for the renewal and then revoke the new token as well: the signed-out device is left with no working token.
    /// </summary>
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_renewal_that_is_committing_when_the_device_is_signed_out_leaves_no_working_token(bool allOthers)
    {
        var (userId, victim, keeper) = await database.TwoDevicesAsync();
        await using var renewing = database.NewRequest(victim.RawToken);
        await using var signingOut = database.NewRequest(keeper.RawToken);
        var release = renewing.Gate.Hold();

        var renewal = renewing.Sessions.RenewAsync(default);
        await renewing.Gate.Reached;
        var signOut = SignOutAsync(signingOut, userId, victim.SessionId, allOthers);

        await database.WaitUntilBlockedAsync();
        Assert.False(signOut.IsCompleted, "the sign-out must wait for the renewal that holds the account row");
        release();

        Assert.NotNull(await renewal);
        await signOut;

        Assert.Equal(0, await database.ActiveTokensAsync(victim.SessionId));
        Assert.True(await database.SessionRevokedAsync(victim.SessionId));
        // The refresh cookie the renewal handed to the signed-out device does not work.
        await using var later = database.NewRequest(renewing.Cookies.RefreshToken);
        Assert.Null(await later.Sessions.RenewAsync(default));
        // The device that stays is untouched.
        Assert.False(await database.SessionRevokedAsync(keeper.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(keeper.SessionId));
    }

    /// <summary>
    /// The sign-out has written the new stamp and revoked the tokens but not yet committed; the renewal starts in the
    /// meantime with the old stamp. It must wait and then be refused: no new token appears.
    /// </summary>
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_renewal_that_starts_while_the_sign_out_is_committing_is_refused(bool allOthers)
    {
        var (userId, victim, keeper) = await database.TwoDevicesAsync();
        await using var renewing = database.NewRequest(victim.RawToken);
        await using var signingOut = database.NewRequest(keeper.RawToken);
        var release = signingOut.Gate.Hold();

        var signOut = SignOutAsync(signingOut, userId, victim.SessionId, allOthers);
        await signingOut.Gate.Reached;
        var renewal = renewing.Sessions.RenewAsync(default);

        await database.WaitUntilBlockedAsync();
        Assert.False(renewal.IsCompleted, "the renewal must wait for the sign-out that holds the account row");
        release();

        await signOut;
        Assert.Null(await renewal);

        Assert.Equal(0, await database.ActiveTokensAsync(victim.SessionId));
        Assert.Equal(1, await database.TokensAsync(victim.SessionId));
        Assert.True(await database.SessionRevokedAsync(victim.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(keeper.SessionId));
    }

    [PostgresFact]
    public async Task A_renewal_after_the_sign_out_is_refused()
    {
        var (userId, victim, keeper) = await database.TwoDevicesAsync();
        await using var signingOut = database.NewRequest(keeper.RawToken);
        await SignOutAsync(signingOut, userId, victim.SessionId, allOthers: false);

        await using var renewing = database.NewRequest(victim.RawToken);
        Assert.Null(await renewing.Sessions.RenewAsync(default));
        Assert.Equal(1, await database.TokensAsync(victim.SessionId));
    }

    /// <summary>The session row is revoked but a token was left behind (an interrupted older sign-out): no renewal.</summary>
    [PostgresFact]
    public async Task A_session_that_is_revoked_is_not_renewed_even_when_a_token_is_left()
    {
        var (_, victim, _) = await database.TwoDevicesAsync();
        await database.RevokeSessionRowOnlyAsync(victim.SessionId);
        await using var renewing = database.NewRequest(victim.RawToken);

        Assert.Null(await renewing.Sessions.RenewAsync(default));

        Assert.Equal(1, await database.TokensAsync(victim.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(victim.SessionId));
        Assert.Null(renewing.Cookies.RefreshToken);
    }

    [PostgresFact]
    public async Task A_sign_out_that_ends_nothing_changes_neither_the_stamp_nor_the_messages()
    {
        var (userId, victim, keeper) = await database.TwoDevicesAsync();
        await using var first = database.NewRequest(keeper.RawToken);
        await SignOutAsync(first, userId, victim.SessionId, allOthers: true);
        var stamp = await database.StampAsync(userId);
        await using var second = database.NewRequest(keeper.RawToken);

        await Assert.ThrowsAsync<SessionNotFoundException>(() =>
            new RevokeSessionHandler(second.Actions).HandleAsync(new RevokeSession(userId, victim.SessionId), default));
        var none = await new RevokeOtherSessionsHandler(second.Actions).HandleAsync(new RevokeOtherSessions(userId), default);

        Assert.Equal(0, none.Revoked);
        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.Equal(1, await database.ActiveTokensAsync(keeper.SessionId));
    }

    /// <summary>
    /// Two devices sign each other out. The first commit wins; the other request comes from a device that is already signed
    /// out, so it is refused (401), changes nothing and issues no token. Both orders, both commands.
    /// </summary>
    [PostgresTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_signed_out_device_cannot_sign_out_the_device_that_signed_it_out(bool firstIsVictim, bool allOthers)
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        var (winner, loser) = firstIsVictim ? (b, a) : (a, b);
        await using var first = database.NewRequest(winner.RawToken);
        await SignOutAsync(first, userId, loser.SessionId, allOthers);
        var stamp = await database.StampAsync(userId);

        await using var second = database.NewRequest(loser.RawToken);
        await Assert.ThrowsAsync<SessionExpiredException>(() => SignOutAsync(second, userId, winner.SessionId, allOthers));

        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.False(await database.SessionRevokedAsync(winner.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(winner.SessionId));
        Assert.True(await database.SessionRevokedAsync(loser.SessionId));
        Assert.Equal(0, await database.ActiveTokensAsync(loser.SessionId));
        Assert.Null(second.Cookies.Cookie);
        // The device that stays signed in still renews and can sign out others.
        await using var renewing = database.NewRequest(winner.RawToken);
        Assert.NotNull(await renewing.Sessions.RenewAsync(default));
    }

    /// <summary>
    /// The same, with the two sign-outs really concurrent: the first holds its commit, the second starts and must wait for
    /// the account row, then see its own device revoked and be refused.
    /// </summary>
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_devices_signing_each_other_out_at_once_leave_exactly_one_signed_in(bool allOthers)
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await using var first = database.NewRequest(b.RawToken);
        await using var second = database.NewRequest(a.RawToken);
        var release = first.Gate.Hold();

        var firstSignOut = SignOutAsync(first, userId, a.SessionId, allOthers);
        await first.Gate.Reached;
        var secondSignOut = SignOutAsync(second, userId, b.SessionId, allOthers);

        await database.WaitUntilBlockedAsync();
        Assert.False(secondSignOut.IsCompleted, "the second sign-out must wait for the account row");
        release();

        await firstSignOut;
        await Assert.ThrowsAsync<SessionExpiredException>(() => secondSignOut);

        Assert.True(await database.SessionRevokedAsync(a.SessionId));
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
        Assert.Equal(0, await database.ActiveTokensAsync(a.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(b.SessionId));
        Assert.Null(second.Cookies.Cookie);
        await using var renewing = database.NewRequest(b.RawToken);
        Assert.NotNull(await renewing.Sessions.RenewAsync(default));
    }

    /// <summary>
    /// The lower layer only (no handler, an untracked user): <c>SaveAndEndSessionsAsync</c> refuses a caller whose device was
    /// signed out and revokes nothing. The handlers, with their real writes and cookies, are tested below.
    /// </summary>
    [PostgresFact]
    public async Task SaveAndEndSessions_refuses_a_signed_out_caller_and_revokes_nothing()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await using var signingOut = database.NewRequest(b.RawToken);
        await SignOutAsync(signingOut, userId, a.SessionId, allOthers: false);

        await using var stale = database.NewRequest(a.RawToken);
        var user = (await new PostgresUserIdentityRepository(stale.Db).GetSessionUserAsync(userId, default))!;
        await Assert.ThrowsAsync<SessionExpiredException>(() => stale.Actions.SaveAndEndSessionsAsync(user, keepCurrent: true, default));

        Assert.Null(stale.Cookies.Cookie);
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(b.SessionId));
    }

    /// <summary>
    /// The real <c>ChangePasswordHandler</c> from a device that was signed out meanwhile: refused with 401, the password,
    /// the stamp and the outbox are untouched (the whole transaction is rolled back), no access cookie is issued, and the
    /// device that signed it out stays signed in.
    /// </summary>
    [PostgresFact]
    public async Task ChangePassword_from_a_signed_out_device_rolls_back_and_issues_no_cookie()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await using var signingOut = database.NewRequest(b.RawToken);
        await SignOutAsync(signingOut, userId, a.SessionId, allOthers: false);
        var stamp = await database.StampAsync(userId);
        var password = await database.PasswordAsync(userId);
        var outbox = await database.OutboxCountAsync();

        await using var stale = database.NewRequest(a.RawToken, dbOutbox: true);
        await Assert.ThrowsAsync<SessionExpiredException>(() =>
            new ChangePasswordHandler(stale.Actions).HandleAsync(new ChangePassword(userId, "current", "new-password-1"), default));

        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.Equal(password, await database.PasswordAsync(userId));
        Assert.Equal(outbox, await database.OutboxCountAsync());
        Assert.Null(stale.Cookies.Cookie);
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
        Assert.Equal(1, await database.ActiveTokensAsync(b.SessionId));
    }

    /// <summary>
    /// The real <c>ChangePasswordHandler</c> from an active device: the password and the stamp are written, the other
    /// device is signed out, the messages are in the outbox, and the access cookie appears only after the commit (it is
    /// still absent while the commit is held).
    /// </summary>
    [PostgresFact]
    public async Task ChangePassword_from_an_active_device_issues_the_cookie_only_after_the_commit()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        var stamp = await database.StampAsync(userId);
        var password = await database.PasswordAsync(userId);
        var outbox = await database.OutboxCountAsync();
        await using var request = database.NewRequest(b.RawToken, dbOutbox: true);
        var release = request.Gate.Hold();

        var change = new ChangePasswordHandler(request.Actions).HandleAsync(new ChangePassword(userId, "current", "new-password-1"), default);
        await request.Gate.Reached;
        Assert.Null(request.Cookies.Cookie);
        Assert.Equal(password, await database.PasswordAsync(userId));
        release();
        await change;

        Assert.NotNull(request.Cookies.Cookie);
        Assert.NotEqual(stamp, await database.StampAsync(userId));
        Assert.Equal("hashed:new-password-1", await database.PasswordAsync(userId));
        Assert.True(await database.OutboxCountAsync() > outbox);
        Assert.True(await database.SessionRevokedAsync(a.SessionId));
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
        await using var renewing = database.NewRequest(b.RawToken);
        Assert.NotNull(await renewing.Sessions.RenewAsync(default));
    }

    /// <summary>The real <c>UnlinkGoogleHandler</c> from a signed-out device: refused, Google stays linked, nothing queued, no cookie.</summary>
    [PostgresFact]
    public async Task UnlinkGoogle_from_a_signed_out_device_rolls_back_and_issues_no_cookie()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await database.LinkGoogleAsync(userId);
        await using var signingOut = database.NewRequest(b.RawToken);
        await SignOutAsync(signingOut, userId, a.SessionId, allOthers: false);
        var stamp = await database.StampAsync(userId);
        var outbox = await database.OutboxCountAsync();

        await using var stale = database.NewRequest(a.RawToken, dbOutbox: true);
        await Assert.ThrowsAsync<SessionExpiredException>(() =>
            new UnlinkGoogleHandler(stale.Actions, new AlwaysConfirmedProofs()).HandleAsync(new UnlinkGoogle(userId), default));

        Assert.Equal(stamp, await database.StampAsync(userId));
        Assert.NotNull(await database.GoogleSubjectAsync(userId));
        Assert.Equal(outbox, await database.OutboxCountAsync());
        Assert.Null(stale.Cookies.Cookie);
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
    }

    /// <summary>The real <c>UnlinkGoogleHandler</c> from an active device: written and queued, cookie only after the commit.</summary>
    [PostgresFact]
    public async Task UnlinkGoogle_from_an_active_device_issues_the_cookie_only_after_the_commit()
    {
        var (userId, a, b) = await database.TwoDevicesAsync();
        await database.LinkGoogleAsync(userId);
        var stamp = await database.StampAsync(userId);
        var outbox = await database.OutboxCountAsync();
        await using var request = database.NewRequest(b.RawToken, dbOutbox: true);
        var release = request.Gate.Hold();

        var unlink = new UnlinkGoogleHandler(request.Actions, new AlwaysConfirmedProofs()).HandleAsync(new UnlinkGoogle(userId), default);
        await request.Gate.Reached;
        Assert.Null(request.Cookies.Cookie);
        Assert.NotNull(await database.GoogleSubjectAsync(userId));
        release();
        await unlink;

        Assert.NotNull(request.Cookies.Cookie);
        Assert.Null(await database.GoogleSubjectAsync(userId));
        Assert.NotEqual(stamp, await database.StampAsync(userId));
        Assert.True(await database.OutboxCountAsync() > outbox);
        // Unlinking ends no session.
        Assert.False(await database.SessionRevokedAsync(a.SessionId));
        Assert.False(await database.SessionRevokedAsync(b.SessionId));
    }

    private static Task SignOutAsync(PostgresRequest request, Guid userId, Guid sessionId, bool allOthers) =>
        allOthers
            ? new RevokeOtherSessionsHandler(request.Actions).HandleAsync(new RevokeOtherSessions(userId), default)
            : new RevokeSessionHandler(request.Actions).HandleAsync(new RevokeSession(userId, sessionId), default);
}

/// <summary>A theory that runs on a real PostgreSQL; skipped (and reported so) when there is no server.</summary>
public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (PostgresDatabase.Unavailable is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>A fact that runs on a real PostgreSQL; skipped (and reported so) when there is no server.</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (PostgresDatabase.Unavailable is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>A device of the test: its session and the raw value of its refresh cookie.</summary>
public sealed record TestDevice(Guid SessionId, string RawToken);

/// <summary>A scratch database with the real migrations, created for one test class and dropped afterwards.</summary>
public sealed class PostgresDatabase : IAsyncLifetime
{
    static PostgresDatabase() =>
        // Like the service (Shared.Infrastructure RegisterPostgres); before the first Npgsql use of the process.
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

    private static readonly string Server = Environment.GetEnvironmentVariable("FRTECH_TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres";

    private static readonly Lazy<string?> Probe = new(() =>
    {
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server) { Timeout = 3 }.ConnectionString);
            connection.Open();
            return null;
        }
        catch (Exception exception)
        {
            return $"No PostgreSQL at FRTECH_TEST_POSTGRES / 127.0.0.1:5432 ({exception.GetType().Name}); start the local stack.";
        }
    });

    private readonly string _name = $"identity_race_{Guid.NewGuid():N}";
    private Guid _roleId;

    /// <summary>Why the tests cannot run, or null when a server answers.</summary>
    public static string? Unavailable => Probe.Value;

    internal string ConnectionString => new NpgsqlConnectionStringBuilder(Server) { Database = _name, Pooling = false }.ConnectionString;

    public async Task InitializeAsync()
    {
        if (Unavailable is not null)
        {
            return;
        }

        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        await using var db = NewContext();
        await db.Database.MigrateAsync();
        var role = new Role("User");
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        _roleId = role.Id;
    }

    public async Task DisposeAsync()
    {
        if (Unavailable is not null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    internal IdentityDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(ConnectionString).AddInterceptors(interceptors).Options);

    /// <summary>One request of the server: its own connection and cookies; <paramref name="refreshCookie"/> is what the browser sends.</summary>
    public PostgresRequest NewRequest(string? refreshCookie = null, bool dbOutbox = false)
    {
        var gate = new CommitGate();
        return new PostgresRequest(NewContext(gate), gate, refreshCookie, dbOutbox);
    }

    /// <summary>Rows of the transactional outbox (what the services would send after the commit).</summary>
    public async Task<int> OutboxCountAsync()
    {
        await using var db = NewContext();
        return await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().CountAsync();
    }

    public async Task<string> PasswordAsync(Guid userId)
    {
        await using var db = NewContext();
        return await db.Identities.Where(u => u.Id == userId).Select(u => u.Password).SingleAsync();
    }

    public async Task<string?> GoogleSubjectAsync(Guid userId)
    {
        await using var db = NewContext();
        return await db.Identities.Where(u => u.Id == userId).Select(u => u.GoogleSubject).SingleAsync();
    }

    public async Task LinkGoogleAsync(Guid userId)
    {
        await using var db = NewContext();
        await db.Identities.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.GoogleSubject, $"google-{Guid.NewGuid():N}"));
    }

    /// <summary>An account with two signed-in devices: the first is the one that gets signed out, the second stays.</summary>
    public async Task<(Guid UserId, TestDevice Victim, TestDevice Keeper)> TwoDevicesAsync()
    {
        await using var setup = NewContext();
        var user = new _Identity($"race-{Guid.NewGuid():N}@example.com", "hash", _roleId, "1", DateTime.UtcNow);
        setup.Identities.Add(user);
        await setup.SaveChangesAsync();

        var victim = await SignInAsync(user.Id);
        var keeper = await SignInAsync(user.Id);
        return (user.Id, victim, keeper);
    }

    private async Task<TestDevice> SignInAsync(Guid userId)
    {
        await using var request = NewRequest();
        var user = (await new PostgresUserIdentityRepository(request.Db).GetSessionUserAsync(userId, default))!;
        await request.Sessions.StartAsync(user, rememberMe: false, SessionMethod.Password, TwoFactorDecision.On(user.TwoFactorEnabledAt), firstSignIn: true, secondStepVerified: false, default);
        var raw = request.Cookies.RefreshToken!;
        var session = await request.Db.RefreshTokens.AsNoTracking()
            .SingleAsync(t => t.TokenHash == RefreshTokenValue.Hash(raw));
        return new TestDevice(session.FamilyId, raw);
    }

    public async Task<int> TokensAsync(Guid sessionId)
    {
        await using var db = NewContext();
        return await db.RefreshTokens.CountAsync(t => t.FamilyId == sessionId);
    }

    public async Task<int> ActiveTokensAsync(Guid sessionId)
    {
        await using var db = NewContext();
        return await db.RefreshTokens.CountAsync(t => t.FamilyId == sessionId && t.RevokedAt == null && t.ReplacedAt == null);
    }

    public async Task<bool> SessionRevokedAsync(Guid sessionId)
    {
        await using var db = NewContext();
        return await db.UserSessions.AnyAsync(s => s.Id == sessionId && s.RevokedAt != null);
    }

    public async Task<Guid> StampAsync(Guid userId)
    {
        await using var db = NewContext();
        return await db.Identities.Where(u => u.Id == userId).Select(u => u.AccessStamp).SingleAsync();
    }

    public async Task RevokeSessionRowOnlyAsync(Guid sessionId)
    {
        await using var db = NewContext();
        await db.UserSessions.Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, DateTime.UtcNow));
    }

    /// <summary>Waits until a backend of this database waits for a lock held by another transaction.</summary>
    public async Task WaitUntilBlockedAsync()
    {
        await using var connection = new NpgsqlConnection(Server);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = @name AND wait_event_type = 'Lock'", connection);
        command.Parameters.AddWithValue("name", _name);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if ((long)(await command.ExecuteScalarAsync())! > 0)
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("No transaction is waiting for a lock.");
    }

    /// <summary>A backend of the test database that waits for a lock, with what it runs and the table locks it already holds.</summary>
    internal sealed record WaitingBackend(int Pid, string State, string WaitEventType, string WaitEvent, string Query, int[] BlockedBy,
        string[] TableLocks);

    /// <summary>
    /// Waits until a backend of this database waits for a lock held by the backend <paramref name="blockerPid"/> and returns every
    /// such backend. Unlike <see cref="WaitUntilBlockedAsync"/> it says which statement waits and for whom.
    /// </summary>
    internal async Task<IReadOnlyList<WaitingBackend>> WaitUntilBlockedByAsync(int blockerPid)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT a.pid, a.state, a.wait_event_type, a.wait_event, a.query,
                   pg_blocking_pids(a.pid) AS blocked_by,
                   ARRAY(SELECT l.mode FROM pg_locks l WHERE l.pid = a.pid AND l.granted
                         AND l.locktype = 'relation' AND l.relation = '"Identities"'::regclass) AS table_locks
            FROM pg_stat_activity a
            WHERE a.datname = current_database() AND a.wait_event_type = 'Lock' AND @activationPid = ANY(pg_blocking_pids(a.pid))
            """, connection);
        command.Parameters.AddWithValue("activationPid", blockerPid);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var rows = new List<WaitingBackend>();
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    rows.Add(new WaitingBackend(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                        reader.GetString(4), reader.GetFieldValue<int[]>(5), reader.GetFieldValue<string[]>(6)));
                }
            }

            if (rows.Count > 0)
            {
                return rows;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"No backend waits for a lock held by process {blockerPid}.");
    }
}

/// <summary>The services of one server request on its own database connection, built like the real ones.</summary>
public sealed class PostgresRequest : IAsyncDisposable
{
    internal PostgresRequest(IdentityDbContext db, CommitGate gate, string? refreshCookie, bool dbOutbox = false)
    {
        Db = db;
        Gate = gate;
        Cookies.RefreshToken = refreshCookie;
        IMessagePublisher publisher = dbOutbox ? new DbOutboxPublisher(db) : Publisher;
        var links = Options.Create(new AccountLinksConfiguration());
        var time = TimeProvider.System;
        var refreshTokens = new PostgresRefreshTokenRepository(db);
        var browsers = new PostgresKnownBrowserRepository(db);
        BrowserScope = new KnownBrowserScope(Cookies, browsers, time);
        var sessionRepository = new PostgresUserSessionRepository(db, browsers, NullLogger<PostgresUserSessionRepository>.Instance);
        Sessions = new SessionService(refreshTokens, sessionRepository, new NewSignInAlert(publisher, links), new FakeRequestClient(),
            new PostgresUserIdentityRepository(db), new FakeAuthenticator(), Cookies, time, Options.Create(new RefreshTokenConfiguration()),
            NullLogger<SessionService>.Instance);
        Actions = new AccountActions(new PostgresAccountRepository(db), sessionRepository, Sessions,
            new SignInThrottle(new FakeSignInAttemptRepository(), time, Options.Create(new SignInThrottlingConfiguration()), BrowserScope),
            new FakePasswordManager(), publisher, new UnitOfWork(db), time, links);
    }

    internal IdentityDbContext Db { get; }
    internal CommitGate Gate { get; }
    internal FakeHttpContextTokenService Cookies { get; } = new();
    internal KnownBrowserScope BrowserScope { get; }
    internal SignInThrottle Throttle => new(new PostgresSignInAttemptRepository(Db), TimeProvider.System,
        Options.Create(new SignInThrottlingConfiguration()), BrowserScope);
    internal TwoFactorCodes TwoFactor { get; } = new(new FakeSecretProtector(), TimeProvider.System);
    internal FakeMessagePublisher Publisher { get; } = new();
    public SessionService Sessions { get; }
    public AccountActions Actions { get; }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}

/// <summary>Holds a commit of its connection until released, so the test controls what runs while it is open.</summary>
internal sealed class CommitGate : DbTransactionInterceptor
{
    private TaskCompletionSource? _hold;
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when a commit arrived at the gate.</summary>
    public Task Reached => _reached.Task;

    /// <summary>The next commits wait; the returned action lets them go.</summary>
    public Action Hold()
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _hold = hold;
        return () => hold.TrySetResult();
    }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
        TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (_hold is { } hold)
        {
            _reached.TrySetResult();
            await hold.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }

        return result;
    }
}

/// <summary>
/// Writes the messages as rows of the real outbox table, in the unit of work of the request, like the MassTransit EF outbox
/// does: they are saved with the changes and are gone when the transaction rolls back.
/// </summary>
internal sealed class DbOutboxPublisher(IdentityDbContext db) : IMessagePublisher
{
    public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class =>
        PublishAsync(message, Guid.NewGuid(), cancellationToken);

    public Task PublishAsync<T>(T message, Guid messageId, CancellationToken cancellationToken) where T : class
    {
        db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().Add(new MassTransit.EntityFrameworkCoreIntegration.OutboxMessage
        {
            MessageId = messageId,
            ContentType = "application/json",
            MessageType = typeof(T).FullName!,
            Body = "{}",
            SentTime = DateTime.UtcNow,
            EnqueueTime = DateTime.UtcNow,
        });
        return Task.CompletedTask;
    }
}
