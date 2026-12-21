using System.Reflection;
using Identity.Application.Security;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Sessions shown in the settings; starting one stores its first refresh token in <see cref="FakeRefreshTokenRepository"/>.</summary>
internal sealed class FakeUserSessionRepository(
    FakeRefreshTokenRepository refreshTokens,
    FakeKnownBrowserRepository? browsers = null,
    Func<FakeMessagePublisher>? publisher = null,
    Func<Guid, Guid?>? stampOf = null,
    Func<Guid, DateTime?>? twoFactorOf = null) : IUserSessionRepository
{
    public List<UserSession> Sessions { get; } = [];

    /// <summary>Makes the next saves fail, as a broken database would (nothing is stored, queued messages are lost).</summary>
    public Exception? FailWith { get; set; }
    public Action? BeforeStart { get; set; }

    /// <summary>Called inside a start that passed the second step (the SQL cancels a waiting switch-off request there).</summary>
    public Action<Guid>? OnSecondStep { get; set; }

    /// <summary>Alerts counted per account in the current window (same rules as the SQL of <c>PostgresUserSessionRepository</c>).</summary>
    public Dictionary<Guid, (DateTime WindowStartedAt, int SentCount)> AlertLimits { get; } = [];

    public async Task StartAsync(UserSession session, RefreshToken token, Guid accessStamp, TwoFactorDecision twoFactor, string browserHash,
        bool firstSignIn, bool secondStepVerified, string? trustLabel, Func<CancellationToken, Task> onNewBrowser,
        CancellationToken cancellationToken)
    {
        BeforeStart?.Invoke();
        if (stampOf is not null && stampOf(session.UserId) != accessStamp)
        {
            throw new AccountChangedException();
        }

        // The same rule as AccountStampLock.HoldsForSignInAsync: the activation time must still be the decided one.
        if (twoFactor.IsChecked && twoFactorOf is not null && twoFactorOf(session.UserId) != twoFactor.EnabledAt)
        {
            throw new AccountChangedException();
        }

        var isNew = browsers?.Rows.ContainsKey((session.UserId, browserHash)) != true;
        var remember = true;
        (DateTime, int)? slot = null;
        if (isNew && !firstSignIn)
        {
            slot = TakeAlertSlot(session.UserId, session.CreatedAt);
            if (slot is null)
            {
                // Over the limit: no alert, and the browser is not remembered.
                remember = false;
            }
            else
            {
                await onNewBrowser(cancellationToken);
            }
        }

        // One save for the session, the browser and the queued e-mail: all of it or none of it.
        if (FailWith is { } failure)
        {
            publisher?.Invoke().Discard();
            throw failure;
        }

        Sessions.Add(session);
        await refreshTokens.AddAsync(token, cancellationToken);
        if (remember)
        {
            browsers?.Upsert(session.UserId, browserHash, session.CreatedAt);
        }

        if (secondStepVerified)
        {
            OnSecondStep?.Invoke(session.UserId);
            browsers?.Upsert(session.UserId, browserHash, session.CreatedAt);
            browsers?.Trust(session.UserId, browserHash, trustLabel, session.CreatedAt);
        }

        if (slot is { } taken)
        {
            AlertLimits[session.UserId] = taken;
        }

        publisher?.Invoke().Commit();
    }

    /// <summary>The count after one more alert, or null when the account is at the limit within the window.</summary>
    private (DateTime, int)? TakeAlertSlot(Guid userId, DateTime now)
    {
        if (!AlertLimits.TryGetValue(userId, out var row) || row.WindowStartedAt <= now - SignInAlertLimit.Window)
        {
            return (now, 1);
        }

        return row.SentCount < SignInAlertLimit.MaxAlerts ? (row.WindowStartedAt, row.SentCount + 1) : null;
    }

    public Task<IReadOnlyList<UserSession>> GetActiveAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UserSession>>(Sessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.EndsAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .ToList());

    public Task<bool> IsActiveAsync(Guid sessionId, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.Any(s => s.Id == sessionId && s.RevokedAt == null && s.EndsAt > now));

    public Task TouchAsync(Guid sessionId, DateTime now, TimeSpan resolution, CancellationToken cancellationToken)
    {
        if (Sessions.SingleOrDefault(s => s.Id == sessionId) is { } session && session.LastSeenAt <= now - resolution)
        {
            Set(session, nameof(UserSession.LastSeenAt), now);
        }

        return Task.CompletedTask;
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, DateTime now, CancellationToken cancellationToken)
    {
        var session = Sessions.SingleOrDefault(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null);
        if (session is null)
        {
            return false;
        }

        Set(session, nameof(UserSession.RevokedAt), now);
        await refreshTokens.RevokeFamilyAsync(sessionId, now, cancellationToken);
        return true;
    }

    public async Task<int> RevokeAllAsync(Guid userId, Guid? keepSessionId, string? keepBrowserHash, DateTime now,
        CancellationToken cancellationToken)
    {
        browsers?.Forget(userId, keepBrowserHash);
        // Same as the SQL: sessions, then every refresh token of the user outside the kept family.
        var ended = Sessions.Where(s => s.UserId == userId && s.Id != keepSessionId && s.RevokedAt == null).ToList();
        foreach (var session in ended)
        {
            Set(session, nameof(UserSession.RevokedAt), now);
        }

        foreach (var family in refreshTokens.Tokens.Where(t => t.UserId == userId && t.FamilyId != keepSessionId)
                     .Select(t => t.FamilyId).Distinct().ToList())
        {
            await refreshTokens.RevokeFamilyAsync(family, now, cancellationToken);
        }

        return ended.Count;
    }

    public Task ClearTrustAsync(Guid userId, CancellationToken cancellationToken) =>
        browsers?.ClearTrustAsync(userId, cancellationToken) ?? Task.CompletedTask;

    public Task<int> DeleteEndedAsync(DateTime before, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.RemoveAll(s => s.EndsAt < before || s.RevokedAt < before));

    private static void Set(object target, string property, object? value) =>
        target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public)!.SetValue(target, value);
}

internal sealed class FakeRequestClient : IRequestClient
{
    public string? UserAgent { get; set; } =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";

    public string? IpAddress { get; set; } = "83.24.10.7";
}

/// <summary>Tickets kept in memory: a ticket is its key; expiry follows the fake clock.</summary>
internal sealed class FakeSignInTickets(TimeProvider time) : ISignInTickets
{
    private readonly Dictionary<string, (SignInTicketPurpose Purpose, SignInTicket Ticket, DateTimeOffset Until)> _issued = [];

    public string Issue(SignInTicketPurpose purpose, SignInTicket ticket, TimeSpan lifetime)
    {
        var value = $"ticket-{purpose}-{_issued.Count + 1}";
        _issued[value] = (purpose, ticket, time.GetUtcNow() + lifetime);
        return value;
    }

    public SignInTicket? Read(SignInTicketPurpose purpose, string value) =>
        _issued.TryGetValue(value, out var entry) && entry.Purpose == purpose && time.GetUtcNow() < entry.Until
            ? entry.Ticket
            : null;
}

/// <summary>Reversible "encryption": enough to check that the stored value is not the plain secret.</summary>
internal sealed class FakeSecretProtector : ISecretProtector
{
    public string Protect(string value) => "protected:" + value;

    /// <summary>Called for every unprotect (a real authenticator-code check does one).</summary>
    public Action? OnUnprotect { get; set; }

    public string? Unprotect(string value)
    {
        OnUnprotect?.Invoke();
        return value.StartsWith("protected:", StringComparison.Ordinal) ? value["protected:".Length..] : null;
    }
}

/// <summary>Account reads over a shared list of users (the same list as <see cref="FakeUserRepository"/>).</summary>
internal sealed class FakeAccountRepository(List<_Identity>? users = null) : IAccountRepository
{
    public List<_Identity> Users { get; } = users ?? [];
    public int SignInReads { get; private set; }

    public _Identity Add(string email = "anna@example.com")
    {
        var user = new _Identity(email, "hashed:password1", Guid.NewGuid(), "2026-12-05", DateTime.UtcNow);
        Users.Add(user);
        return user;
    }

    public Task<AccountDto?> GetAccountAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Id == id && !u.IsDeleted) is { } u
            ? new AccountDto(u.Id, u.Email, u.CreatedAt, u.EmailConfirmedAt, u.HasPassword, u.PendingEmail,
                u.IsTwoFactorEnabled, u.RecoveryCodes.Count(c => c.UsedAt == null),
                new AccountGoogleDto(u.GoogleSubject is not null, u.GoogleEmail))
            : null);

    public async Task<AccountDto?> GetAccountByStampAsync(Guid id, Guid accessStamp, CancellationToken cancellationToken) =>
        Users.Any(u => u.Id == id && u.AccessStamp == accessStamp) ? await GetAccountAsync(id, cancellationToken) : null;

    public Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken, bool includeDeletedBySelf = false) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Id == id && (!u.IsDeleted || (includeDeletedBySelf && u.IsDeletedBySelf))));

    public Task<_Identity?> GetForUpdateLockedAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Id == id && !u.IsDeleted));

    public Task<_Identity?> GetUntrackedAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Id == id && !u.IsDeleted));

    public Task<_Identity?> GetForUpdateByStampAsync(Guid id, Guid accessStamp, CancellationToken cancellationToken) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Id == id && !u.IsDeleted && u.AccessStamp == accessStamp));

    public Task<_Identity?> GetForClaimAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Users.FirstOrDefault(u => u.Email == email));

    public Task<_Identity?> GetForSignInAsync(string email, CancellationToken cancellationToken)
    {
        SignInReads++;
        return Task.FromResult(Users.FirstOrDefault(u => u.Email == email && (!u.IsDeleted || u.IsDeletedBySelf)));
    }

    public Task<bool> IsEmailTakenAsync(string email, Guid exceptUserId, CancellationToken cancellationToken) =>
        Task.FromResult(Users.Any(u => u.Email == email && u.Id != exceptUserId));
}

/// <summary>Reversible "encryption" of the per-code HMAC keys: enough to check that the stored value is not the plain key.</summary>
internal sealed class FakeSignInCodeKeys : ISignInCodeKeys
{
    public string Protect(byte[] value) => "protected:" + Convert.ToBase64String(value);

    public byte[]? Unprotect(string value) =>
        value.StartsWith("protected:", StringComparison.Ordinal) ? Convert.FromBase64String(value["protected:".Length..]) : null;
}
