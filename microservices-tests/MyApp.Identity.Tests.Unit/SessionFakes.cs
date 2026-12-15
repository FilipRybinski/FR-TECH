using System.Reflection;
using Identity.Application.Account;
using Identity.Application.Queries.SignIn;
using Identity.Application.Services;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MyApp.Identity.Tests.Unit;

internal sealed class FakeRefreshTokenRepository : IRefreshTokenRepository
{
    public List<RefreshToken> Tokens { get; } = [];

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(Tokens.SingleOrDefault(t => t.TokenHash == tokenHash));

    public Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        Tokens.Add(token);
        return Task.CompletedTask;
    }

    public Task<bool> TryReplaceAsync(Guid tokenId, RefreshToken replacement, DateTime now, CancellationToken cancellationToken)
    {
        var token = Tokens.Single(t => t.Id == tokenId);
        if (token.IsReplaced || token.IsRevoked)
        {
            return Task.FromResult(false);
        }

        Set(token, nameof(RefreshToken.ReplacedAt), now);
        Set(token, nameof(RefreshToken.ReplacedById), replacement.Id);
        Tokens.Add(replacement);
        return Task.FromResult(true);
    }

    public Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken)
    {
        foreach (var token in Tokens.Where(t => t.FamilyId == familyId && !t.IsRevoked)) Set(token, nameof(RefreshToken.RevokedAt), now);
        return Task.CompletedTask;
    }

    public Task RevokeAllForUserAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        foreach (var token in Tokens.Where(t => t.UserId == userId && !t.IsRevoked)) Set(token, nameof(RefreshToken.RevokedAt), now);
        return Task.CompletedTask;
    }

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        Task.FromResult(Tokens.RemoveAll(t => t.ExpiresAt < before || t.RevokedAt < before || t.ReplacedAt < before));

    private static void Set(object target, string property, object? value) =>
        target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public)!.SetValue(target, value);
}

/// <summary>Same rules as the SQL statement of <c>PostgresSignInAttemptRepository</c>.</summary>
internal sealed class FakeSignInAttemptRepository : ISignInAttemptRepository
{
    public Dictionary<string, (int Count, DateTime WindowStart, DateTime? LockedUntil)> Rows { get; } = [];

    public Task<DateTime?> GetLockedUntilAsync(string key, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.TryGetValue(key, out var row) && row.LockedUntil > now ? row.LockedUntil : null);

    public Task<DateTime?> RegisterFailureAsync(string key, DateTime now, TimeSpan window, int maxFailures, TimeSpan lockout,
        CancellationToken cancellationToken)
    {
        if (!Rows.TryGetValue(key, out var row) || row.WindowStart <= now - window)
        {
            row = (0, now, row.LockedUntil);
        }

        if (row.Count + 1 >= maxFailures)
        {
            Rows[key] = (0, now, now + lockout);
            return Task.FromResult<DateTime?>(now + lockout);
        }

        Rows[key] = (row.Count + 1, row.WindowStart, row.LockedUntil);
        return Task.FromResult<DateTime?>(null);
    }

    public Task ResetAsync(string key, CancellationToken cancellationToken)
    {
        Rows.Remove(key);
        return Task.CompletedTask;
    }

    public Task<int> DeleteStaleAsync(DateTime before, DateTime now, CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>The browsers each account has signed in from (same rules as the SQL of <c>PostgresUserSessionRepository</c>).</summary>
internal sealed class FakeKnownBrowserRepository : IKnownBrowserRepository
{
    public Dictionary<(Guid UserId, string Hash), (DateTime FirstSeenAt, DateTime LastSeenAt)> Rows { get; } = [];

    public void Upsert(Guid userId, string hash, DateTime now) =>
        Rows[(userId, hash)] = Rows.TryGetValue((userId, hash), out var row) ? (row.FirstSeenAt, now) : (now, now);

    /// <summary>Forgets the browsers of the account except <paramref name="keepHash"/>.</summary>
    public void Forget(Guid userId, string? keepHash) =>
        Rows.Keys.Where(key => key.UserId == userId && key.Hash != keepHash).ToList().ForEach(key => Rows.Remove(key));

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken)
    {
        var stale = Rows.Where(r => r.Value.LastSeenAt < before).Select(r => r.Key).ToList();
        stale.ForEach(key => Rows.Remove(key));
        return Task.FromResult(stale.Count);
    }
}

/// <summary>Builds the session services with fakes.</summary>
internal sealed class SessionKit(FakeUserRepository users, TimeProvider time)
{
    public FakeHttpContextTokenService Cookies { get; } = new();
    public FakeAuthenticator Authenticator { get; } = new();
    public FakeRefreshTokenRepository RefreshTokens { get; } = new();
    public FakeSignInAttemptRepository Attempts { get; } = new();
    public RefreshTokenConfiguration RefreshConfiguration { get; } = new();
    public SignInThrottlingConfiguration ThrottlingConfiguration { get; } = new();

    public FakeRequestClient Client { get; } = new();
    public FakeSignInTickets Tickets { get; } = new(time);
    public FakeAccountRepository Accounts { get; } = new(users.Users);
    public TwoFactorConfiguration TwoFactorConfiguration { get; } = new();
    public AdministrationConfiguration AdministrationConfiguration { get; } = new();

    public SessionService Sessions => new(RefreshTokens, SessionsRepository, SignInAlert, Client, users, Authenticator, Cookies, time,
        Options.Create(RefreshConfiguration), NullLogger<SessionService>.Instance);

    public NewSignInAlert SignInAlert => new(Publisher, Options.Create(Links));

    public FakeKnownBrowserRepository Browsers { get; } = new();

    public FakeUserSessionRepository SessionsRepository =>
        _sessions ??= new FakeUserSessionRepository(RefreshTokens, Browsers, () => Publisher);
    private FakeUserSessionRepository? _sessions;

    public SignInFlow Flow => new(Sessions, Tickets, users, time, Options.Create(TwoFactorConfiguration),
        Options.Create(AdministrationConfiguration));

    public SignInThrottle Throttle => new(Attempts, time, Options.Create(ThrottlingConfiguration));

    public FakeMessagePublisher Publisher { get; set; } = new();
    public FakeUnitOfWork UnitOfWork { get; set; } = new();
    public FakePasswordManager Passwords { get; } = new();

    public AccountLinksConfiguration Links { get; } = new()
    {
        ConfirmEmailUrl = "https://fr-tech.pl/confirm-email",
        ResetPasswordUrl = "https://fr-tech.pl/reset-password",
        ConfirmEmailChangeUrl = "https://fr-tech.pl/confirm-email-change",
        ConfirmAccountActionUrl = "https://fr-tech.pl/confirm-account-action",
        ForgotPasswordUrl = "https://fr-tech.pl/forgot-password",
        SessionsUrl = "https://fr-tech.pl/app/settings/security",
    };

    public AccountActions Actions => new(Accounts, SessionsRepository, Sessions, Throttle, Passwords, Publisher, UnitOfWork, time,
        Options.Create(Links));

    public SignInHandler SignIn => new(Flow, Throttle, new FakePasswordManager(), Accounts, users, time);

    public FakeEmailSignInCodeRepository SignInCodes => _signInCodes ??= new(id => users.Users.FirstOrDefault(u => u.Id == id)?.AccessStamp);
    private FakeEmailSignInCodeRepository? _signInCodes;
    public SignInCodeConfiguration CodeConfiguration { get; } = new();
    public FakeSecretProtector Protector { get; } = new();
    public FakeSignInCodeKeys Keys { get; } = new();

    public EmailSignInCodes Codes => new(SignInCodes, Keys, time, Options.Create(CodeConfiguration));

    public RequestEmailCodeHandler RequestCode => new(Throttle, Publisher, UnitOfWork, time, Options.Create(CodeConfiguration));

    public SignInWithEmailCodeHandler SignInWithCode => new(Flow, Throttle, Codes, Accounts, time);

    public IssueSignInCodeHandler IssueCode => new(Accounts, Codes, time);

    public ISignInCodeEmails CodeEmails => new SignInCodeEmails(Accounts, Publisher, time);
}

/// <summary>
/// Same rules as the SQL statements of <c>PostgresEmailSignInCodeRepository</c>, including the check that the account
/// still has the access stamp the caller read (<paramref name="stampOf"/> answers the stamp of the account now).
/// </summary>
internal sealed class FakeEmailSignInCodeRepository(Func<Guid, Guid?> stampOf) : IEmailSignInCodeRepository
{
    public Dictionary<Guid, EmailSignInCode> Rows { get; } = [];

    public Task<bool> TryIssueAsync(Guid userId, Guid accessStamp, Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        DateTime expiresAt, SignInCodeConfiguration limits, CancellationToken cancellationToken)
    {
        if (stampOf(userId) != accessStamp)
        {
            return Task.FromResult(false);
        }

        var count = 1;
        var windowStart = now;
        var dailyCount = 1;
        var dailyStart = now;
        if (Rows.TryGetValue(userId, out var row))
        {
            var sameRequest = row.RequestId == requestId;
            var allowed = sameRequest
                ? row.ConsumedAt is null
                : row.CreatedAt <= now - limits.ResendCooldown
                  && (row.IssueWindowStartedAt <= now - limits.SendWindow || row.IssuedCount < limits.MaxSendsPerWindow)
                  && (row.DailyWindowStartedAt <= now - limits.SendDayWindow || row.DailyCount < limits.MaxSendsPerDay);
            if (!allowed)
            {
                return Task.FromResult(false);
            }

            var windowOver = row.IssueWindowStartedAt <= now - limits.SendWindow;
            var dayOver = row.DailyWindowStartedAt <= now - limits.SendDayWindow;
            count = sameRequest ? row.IssuedCount : windowOver ? 1 : row.IssuedCount + 1;
            windowStart = !sameRequest && windowOver ? now : row.IssueWindowStartedAt;
            dailyCount = sameRequest ? row.DailyCount : dayOver ? 1 : row.DailyCount + 1;
            dailyStart = !sameRequest && dayOver ? now : row.DailyWindowStartedAt;
        }

        Rows[userId] = Build(userId, accessStamp, requestId, codeHash, keyProtected, now, expiresAt, count, windowStart, dailyCount, dailyStart);
        return Task.FromResult(true);
    }

    public Task<EmailSignInCodeSecret?> RegisterAttemptAsync(Guid userId, Guid accessStamp, DateTime now, int maxAttempts,
        CancellationToken cancellationToken)
    {
        if (stampOf(userId) != accessStamp || !Rows.TryGetValue(userId, out var row) || row.AccessStamp != accessStamp
            || row.ConsumedAt is not null || row.Attempts >= maxAttempts || row.ExpiresAt <= now)
        {
            return Task.FromResult<EmailSignInCodeSecret?>(null);
        }

        Set(row, nameof(EmailSignInCode.Attempts), row.Attempts + 1);
        return Task.FromResult<EmailSignInCodeSecret?>(
            new EmailSignInCodeSecret { RequestId = row.RequestId, CodeHash = row.CodeHash, KeyProtected = row.KeyProtected });
    }

    public Task<bool> ConsumeAsync(Guid userId, Guid accessStamp, Guid requestId, DateTime now, CancellationToken cancellationToken)
    {
        if (stampOf(userId) != accessStamp || !Rows.TryGetValue(userId, out var row) || row.AccessStamp != accessStamp
            || row.RequestId != requestId || row.ConsumedAt is not null || row.ExpiresAt <= now)
        {
            return Task.FromResult(false);
        }

        Set(row, nameof(EmailSignInCode.ConsumedAt), now);
        return Task.FromResult(true);
    }

    public Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        Rows.Remove(userId);
        return Task.CompletedTask;
    }

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken)
    {
        var stale = Rows.Where(r => r.Value.ExpiresAt < before).Select(r => r.Key).ToList();
        stale.ForEach(key => Rows.Remove(key));
        return Task.FromResult(stale.Count);
    }

    private static EmailSignInCode Build(Guid userId, Guid accessStamp, Guid requestId, byte[] hash, string key, DateTime now, DateTime expiresAt,
        int count, DateTime windowStart, int dailyCount, DateTime dailyStart)
    {
        var row = (EmailSignInCode)Activator.CreateInstance(typeof(EmailSignInCode), nonPublic: true)!;
        Set(row, nameof(EmailSignInCode.UserId), userId);
        Set(row, nameof(EmailSignInCode.RequestId), requestId);
        Set(row, nameof(EmailSignInCode.CodeHash), hash);
        Set(row, nameof(EmailSignInCode.KeyProtected), key);
        Set(row, nameof(EmailSignInCode.CreatedAt), now);
        Set(row, nameof(EmailSignInCode.ExpiresAt), expiresAt);
        Set(row, nameof(EmailSignInCode.IssuedCount), count);
        Set(row, nameof(EmailSignInCode.IssueWindowStartedAt), windowStart);
        Set(row, nameof(EmailSignInCode.AccessStamp), accessStamp);
        Set(row, nameof(EmailSignInCode.DailyCount), dailyCount);
        Set(row, nameof(EmailSignInCode.DailyWindowStartedAt), dailyStart);
        return row;
    }

    private static void Set(object target, string property, object? value) =>
        target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public)!.SetValue(target, value);
}
