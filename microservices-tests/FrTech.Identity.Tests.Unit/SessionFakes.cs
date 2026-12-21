using Microsoft.Extensions.Logging;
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

namespace FrTech.Identity.Tests.Unit;

internal sealed class FakeRefreshTokenRepository(Func<Guid, Guid?>? stampOf = null) : IRefreshTokenRepository
{
    public List<RefreshToken> Tokens { get; } = [];

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(Tokens.SingleOrDefault(t => t.TokenHash == tokenHash));

    public Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        Tokens.Add(token);
        return Task.CompletedTask;
    }

    public Action? BeforeReplace { get; set; }

    public Task<RefreshReplacement> TryReplaceAsync(Guid tokenId, RefreshToken replacement, Guid accessStamp, DateTime now,
        CancellationToken cancellationToken)
    {
        BeforeReplace?.Invoke();
        if (stampOf is not null && stampOf(replacement.UserId) != accessStamp)
        {
            return Task.FromResult(RefreshReplacement.AccountChanged);
        }

        var token = Tokens.Single(t => t.Id == tokenId);
        if (token.IsReplaced || token.IsRevoked)
        {
            return Task.FromResult(RefreshReplacement.Lost);
        }

        Set(token, nameof(RefreshToken.ReplacedAt), now);
        Set(token, nameof(RefreshToken.ReplacedById), replacement.Id);
        Tokens.Add(replacement);
        return Task.FromResult(RefreshReplacement.Replaced);
    }

    public Task<bool> CanRenewDuringGraceAsync(Guid tokenId, Guid userId, Guid accessStamp, DateTime now, TimeSpan grace,
        CancellationToken cancellationToken) =>
        Task.FromResult((stampOf is null || stampOf(userId) == accessStamp)
            && Tokens.Any(t => t.Id == tokenId && t.UserId == userId && !t.IsRevoked
                && t.ReplacedAt >= now - grace && !t.IsExpiredAt(now)));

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
    private readonly Dictionary<string, List<long>> reservations = [];
    private readonly Dictionary<string, long> locks = [];
    private long nextNumber;

    public Dictionary<string, (int Count, DateTime WindowStart, DateTime? LockedUntil)> Rows { get; } = [];

    public Task<DateTime?> GetLockedUntilAsync(string key, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.TryGetValue(key, out var row) && row.LockedUntil > now ? row.LockedUntil : null);

    public Task<SignInReservation> ReserveAsync(string key, DateTime now, TimeSpan window, int maxFailures, TimeSpan lockout,
        CancellationToken cancellationToken)
    {
        if (Rows.TryGetValue(key, out var row) && row.LockedUntil > now)
        {
            return Task.FromResult(new SignInReservation(0, row.LockedUntil));
        }

        if (row.WindowStart <= now - window || row.LockedUntil is not null || !reservations.TryGetValue(key, out var series))
        {
            series = [];
            reservations[key] = series;
            locks.Remove(key);
            row = (0, now, null);
        }

        var number = ++nextNumber;
        series.Add(number);
        if (series.Count >= maxFailures)
        {
            locks[key] = number;
            Rows[key] = (0, row.WindowStart, now + lockout);
            return Task.FromResult(new SignInReservation(number, now + lockout));
        }

        Rows[key] = (series.Count, row.WindowStart, null);
        return Task.FromResult(new SignInReservation(number, null));
    }

    public Task ReleaseAsync(string key, long number, DateTime now, TimeSpan window, bool clearEarlier,
        CancellationToken cancellationToken)
    {
        if (!Rows.TryGetValue(key, out var row) || !reservations.TryGetValue(key, out var series)
            || (row.LockedUntil is { } deadline ? deadline <= now : row.WindowStart <= now - window)
            || series.IndexOf(number) is var index && index < 0)
        {
            return Task.CompletedTask;
        }

        if (clearEarlier)
        {
            series.RemoveRange(0, index + 1);
        }
        else
        {
            series.RemoveAt(index);
        }

        if (locks.TryGetValue(key, out var owner) && owner == number)
        {
            locks.Remove(key);
            row.LockedUntil = null;
        }

        if (row.LockedUntil is null && series.Count == 0)
        {
            Rows.Remove(key);
            reservations.Remove(key);
        }
        else
        {
            Rows[key] = (row.LockedUntil is null ? series.Count : 0, row.WindowStart, row.LockedUntil);
        }

        return Task.CompletedTask;
    }

    public Task<int> DeleteStaleAsync(DateTime before, DateTime now, CancellationToken cancellationToken) => Task.FromResult(0);
}

/// <summary>The browsers each account has signed in from (same rules as the SQL of <c>PostgresUserSessionRepository</c>).</summary>
internal sealed class FakeKnownBrowserRepository(Func<string, Guid?>? userByEmail = null) : IKnownBrowserRepository
{
    public Task<Guid?> FindUserIdAsync(string email, string browserHash, DateTime validSince, CancellationToken cancellationToken)
    {
        var userId = userByEmail?.Invoke(email);
        return Task.FromResult(userId is { } id && Rows.TryGetValue((id, browserHash), out var row)
            && row.LastSeenAt > validSince ? userId : null);
    }

    public Dictionary<(Guid UserId, string Hash), (DateTime FirstSeenAt, DateTime LastSeenAt)> Rows { get; } = [];

    public void Upsert(Guid userId, string hash, DateTime now) =>
        Rows[(userId, hash)] = Rows.TryGetValue((userId, hash), out var row) ? (row.FirstSeenAt, now) : (now, now);

    /// <summary>Trust of a row, same rules as the SQL: a valid grant is kept, otherwise a new one starts.</summary>
    public Dictionary<(Guid UserId, string Hash), (DateTime TrustedAt, DateTime LastUsedAt, string? Label)> TrustRows { get; } = [];

    public void Trust(Guid userId, string hash, string? label, DateTime now)
    {
        var kept = TrustRows.TryGetValue((userId, hash), out var row) && KnownBrowser.IsTrusted(row.TrustedAt, row.LastUsedAt, now);
        TrustRows[(userId, hash)] = (kept ? row.TrustedAt : now, now, label);
    }

    public Task TrustAsync(Guid userId, string browserHash, string? label, DateTime now, CancellationToken cancellationToken)
    {
        Upsert(userId, browserHash, now);
        Trust(userId, browserHash, label, now);
        return Task.CompletedTask;
    }

    public Task<bool> IsTrustedAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.ContainsKey((userId, browserHash)) && TrustRows.TryGetValue((userId, browserHash), out var row)
            && KnownBrowser.IsTrusted(row.TrustedAt, row.LastUsedAt, now));

    public Task<IReadOnlyList<KnownBrowser>> GetTrustedAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<int> ClearTrustAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(TrustRows.Keys.Where(k => k.UserId == userId).ToList().Select(k => TrustRows.Remove(k)).Count());

    public Task<bool> RemoveTrustAsync(Guid userId, string browserHash, CancellationToken cancellationToken) =>
        Task.FromResult(TrustRows.Remove((userId, browserHash)));

    public Task<bool> RememberAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken)
    {
        var added = !Rows.ContainsKey((userId, browserHash));
        Upsert(userId, browserHash, now);
        return Task.FromResult(added);
    }

    /// <summary>Forgets the browsers of the account except <paramref name="keepHash"/>.</summary>
    public void Forget(Guid userId, string? keepHash) =>
        Rows.Keys.Where(key => key.UserId == userId && key.Hash != keepHash).ToList().ForEach(key =>
        {
            Rows.Remove(key);
            TrustRows.Remove(key);
        });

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
    public FakeReauthCookie ReauthCookie { get; } = new();
    public ReauthProofs Proofs => new(ReauthCookie, Cookies, time);
    public FakeAuthenticator Authenticator { get; } = new();
    public FakeRefreshTokenRepository RefreshTokens { get; } = new(id => users.Users.FirstOrDefault(u => u.Id == id)?.AccessStamp);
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

    public FakeKnownBrowserRepository Browsers { get; } = new(email => users.Users.FirstOrDefault(u => u.Email == email)?.Id);

    public FakeTwoFactorDisableRepository DisableRequests { get; } = new();

    public FakeUserSessionRepository SessionsRepository =>
        _sessions ??= new FakeUserSessionRepository(RefreshTokens, Browsers, () => Publisher,
            id => users.Users.FirstOrDefault(u => u.Id == id)?.AccessStamp,
            id => users.Users.FirstOrDefault(u => u.Id == id)?.TwoFactorEnabledAt)
        {
            OnSecondStep = id => DisableRequests.CancelPendingAsync(id, TwoFactorDisableRequest.Reasons.SecondStep, time.GetUtcNow().UtcDateTime, default),
        };
    private FakeUserSessionRepository? _sessions;

    public SignInFlow Flow => new(Sessions, Tickets, users, time, Options.Create(TwoFactorConfiguration),
        Options.Create(AdministrationConfiguration));

    public KnownBrowserScope BrowserScope => new(Cookies, Browsers, time);

    public SignInThrottle Throttle => new(Attempts, time, Options.Create(ThrottlingConfiguration), BrowserScope);

    public FakeMessagePublisher Publisher { get; set; } = new();
    public FakeUnitOfWork UnitOfWork { get; set; } = new();
    public FakePasswordManager Passwords { get; } = new();

    public AccountLinksConfiguration Links { get; } = new()
    {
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

    // The in-memory kit covers the accounts that exist. The registration by code (switch off here) is proved on PostgreSQL in
    // SignUpByCodeTests, so these dependencies are never reached and are deliberately absent.
    private static readonly SignUpLimitsConfiguration NoSignUpLimits = new();

    public RequestEmailCodeHandler RequestCode => new(Throttle, Publisher, UnitOfWork, SignInCodes, null!, new FakeRequestClient(),
        new FakeRequestLanguage(), time, Options.Create(CodeConfiguration), Options.Create(NoSignUpLimits));

    public SignInWithEmailCodeHandler SignInWithCode => SignInWithCodeFor(Throttle);

    public SignInWithEmailCodeHandler SignInWithCodeFor(SignInThrottle throttle) => new(Flow, throttle, Codes, Accounts, null!, null!,
        new FakeRequestClient(), time, Options.Create(CodeConfiguration), Options.Create(new TermsConfiguration()));

    public IssueSignInCodeHandler IssueCode => new(Accounts, SignInCodes, Codes, null!, null!, UnitOfWork,
        Options.Create(CodeConfiguration), time);

    public ISignInCodeEmails CodeEmails => new SignInCodeEmails(Accounts, SignInCodes, Publisher, null!, null!, UnitOfWork,
        Options.Create(CodeConfiguration), Options.Create(NoSignUpLimits), time, CodeEmailLog);

    public CapturingLogger<SignInCodeEmails> CodeEmailLog { get; } = new();
}

/// <summary>
/// Same rules as the SQL statements of <c>PostgresEmailSignInCodeRepository</c>, including the check that the account
/// still has the access stamp the caller read (<paramref name="stampOf"/> answers the stamp of the account now).
/// </summary>
internal sealed class FakeEmailSignInCodeRepository(Func<Guid, Guid?> stampOf) : IEmailSignInCodeRepository
{
    public Dictionary<Guid, EmailSignInCode> Rows { get; } = [];
    public Dictionary<Guid, EmailSignInCodeRequest> Requests { get; } = [];

    public void AddRequest(EmailSignInCodeRequest request) => Requests.Add(request.Id, request);

    public Task<bool> TryBindRequestAsync(Guid requestId, string email, Guid userId, Guid accessStamp, DateTime now,
        CancellationToken cancellationToken)
    {
        if (!Requests.TryGetValue(requestId, out var request) || request.Email != email || request.UserId is not null
            || request.ExpiresAt <= now)
        {
            return Task.FromResult(false);
        }

        Set(request, nameof(EmailSignInCodeRequest.UserId), userId);
        Set(request, nameof(EmailSignInCodeRequest.AccessStamp), accessStamp);
        return Task.FromResult(true);
    }

    public Task<EmailSignInCodeRequest?> GetPendingRequestAsync(Guid requestId, Guid userId, DateTime now,
        CancellationToken cancellationToken) =>
        Task.FromResult(Requests.TryGetValue(requestId, out var request) && request.UserId == userId
            && request.ExpiresAt > now && request.IssuedAt is null ? request : null);

    public async Task<bool> TryIssueAsync(Guid userId, Guid accessStamp, Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        SignInCodeConfiguration limits, CancellationToken cancellationToken)
    {
        if (stampOf(userId) != accessStamp
            || await GetPendingRequestAsync(requestId, userId, now, cancellationToken) is not { } request
            || request.AccessStamp != accessStamp)
        {
            return false;
        }

        Set(request, nameof(EmailSignInCodeRequest.IssuedAt), now);
        var count = 1;
        var windowStart = now;
        var dailyCount = 1;
        var dailyStart = now;
        if (Rows.TryGetValue(userId, out var row))
        {
            var allowed = row.CreatedAt <= now - limits.ResendCooldown
                && (row.IssueWindowStartedAt <= now - limits.SendWindow || row.IssuedCount < limits.MaxSendsPerWindow)
                && (row.DailyWindowStartedAt <= now - limits.SendDayWindow || row.DailyCount < limits.MaxSendsPerDay);
            if (!allowed)
            {
                return false;
            }

            var windowOver = row.IssueWindowStartedAt <= now - limits.SendWindow;
            var dayOver = row.DailyWindowStartedAt <= now - limits.SendDayWindow;
            count = windowOver ? 1 : row.IssuedCount + 1;
            windowStart = windowOver ? now : row.IssueWindowStartedAt;
            dailyCount = dayOver ? 1 : row.DailyCount + 1;
            dailyStart = dayOver ? now : row.DailyWindowStartedAt;
        }

        Rows[userId] = Build(userId, accessStamp, requestId, codeHash, keyProtected, now, request.ExpiresAt, count, windowStart, dailyCount, dailyStart);
        return true;
    }

    public Task<int> DeleteExpiredRequestsAsync(DateTime now, CancellationToken cancellationToken)
    {
        var expired = Requests.Values.Where(request => request.ExpiresAt <= now).Select(request => request.Id).ToList();
        foreach (var id in expired) Requests.Remove(id);
        return Task.FromResult(expired.Count);
    }

    /// <summary>Called for every real e-mail code verification (the proof counts them).</summary>
    public Action? OnVerification { get; set; }

    public Task<EmailSignInCodeSecret?> RegisterAttemptAsync(Guid userId, Guid accessStamp, DateTime now, int maxAttempts,
        CancellationToken cancellationToken)
    {
        OnVerification?.Invoke();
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

/// <summary>Keeps every formatted log line so a test can check what is written, and what is not.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
}
