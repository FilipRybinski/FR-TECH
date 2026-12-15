using ActionTokens.Contracts;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;

namespace MyApp.Identity.Tests.Unit;

internal sealed class FakeUserRepository : IUserIdentityRepository
{
    public List<_Identity> Users { get; } = [];
    public Dictionary<Guid, DateTime> Confirmed { get; } = [];
    public Dictionary<Guid, string> Passwords { get; } = [];

    /// <summary>
    /// Adds an account. It has signed in before by default (so a new browser alerts, as it does for most accounts);
    /// pass <paramref name="signedInBefore"/> = false for an account that never signed in (its first sign-in is silent).
    /// </summary>
    public _Identity AddUser(string email = "anna@example.com", bool confirmed = true, bool signedInBefore = true)
    {
        var user = new _Identity(email, "hash", Guid.NewGuid(), "2026-12-05", DateTime.UtcNow);
        if (confirmed)
        {
            typeof(_Identity).GetProperty(nameof(_Identity.EmailConfirmedAt))!.SetValue(user, DateTime.UtcNow);
        }

        if (signedInBefore)
        {
            SetLastSignIn(user, DateTime.UtcNow.AddDays(-1));
        }

        Users.Add(user);
        return user;
    }

    public Task<IdentityDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id) is { } user
            ? new IdentityDto(user.Id, user.Email, new PreferencesDto("dark", "pl", true, "md"), "User", [], user.GoogleSubject is not null)
            : null);

    public Task<_Identity?> GetSessionUserAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id && !u.IsDeleted));

    public Dictionary<Guid, DateTime> LastSignIn { get; } = [];
    public Dictionary<Guid, DateTime> LastSeen { get; } = [];

    public Task SetLastSignInAsync(Guid id, DateTime now, CancellationToken cancellationToken)
    {
        LastSignIn[id] = now;
        // The database column is the durable "has signed in before" marker the next sign-in reads.
        if (Users.SingleOrDefault(u => u.Id == id) is { } known) SetLastSignIn(known, now); // accounts created in the database by a real flow are not in this list
        return Task.CompletedTask;
    }

    private static void SetLastSignIn(_Identity user, DateTime at) =>
        typeof(_Identity).GetProperty(nameof(_Identity.LastSignInAt))!.SetValue(user, at);

    public Task TouchLastSeenAsync(Guid id, DateTime now, TimeSpan resolution, CancellationToken cancellationToken)
    {
        if (!LastSeen.TryGetValue(id, out var seen) || seen < now - resolution) LastSeen[id] = now;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<InternalUserDto>> GetInternalUsersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InternalUserDto>>(Users.Where(u => ids.Contains(u.Id) && !u.IsDeleted)
            .Select(u => new InternalUserDto(u.Id, u.Email, !u.IsDeactivated, "pl", u.IsEmailConfirmed)).ToList());

    public Task<_Identity?> GetByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Email == email));

    public Task AddAsync(_Identity user, CancellationToken cancellationToken)
    {
        Users.Add(user);
        return Task.CompletedTask;
    }

    public Task UpdatePasswordAsync(Guid id, string securedPassword, CancellationToken cancellationToken)
    {
        Passwords[id] = securedPassword;
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmEmailAsync(Guid id, DateTime confirmedAt, CancellationToken cancellationToken)
    {
        if (Users.All(u => u.Id != id)) return Task.FromResult(false);
        Confirmed.TryAdd(id, confirmedAt);
        return Task.FromResult(true);
    }

    public Task<bool> ResetPasswordAsync(Guid id, string securedPassword, DateTime now, CancellationToken cancellationToken)
    {
        if (Users.All(u => u.Id != id)) return Task.FromResult(false);
        Passwords[id] = securedPassword;
        Confirmed.TryAdd(id, now);
        return Task.FromResult(true);
    }

    public bool IsEmailAlreadyExists(string email) => Users.Any(u => u.Email == email);

    public Task<AccountEmailRecipient?> GetEmailRecipientAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id) is { } user
            ? new AccountEmailRecipient(user.Id, user.Email,
                PreferenceValues.ToValue(user.Preferences?.Language ?? UserPreferences.DefaultLanguage),
                user.IsEmailConfirmed || Confirmed.ContainsKey(user.Id), user.PendingEmail, user.AccessStamp)
            : null);
}

internal sealed class FakeActionTokensClient : IActionTokensClient
{
    public Dictionary<(ActionTokenPurpose, string), Guid> Valid { get; } = [];
    public List<(ActionTokenPurpose Purpose, Guid UserId, Guid RequestId)> Issued { get; } = [];
    public List<(ActionTokenPurpose Purpose, Guid UserId)> Revoked { get; } = [];
    public bool Throttle { get; set; }
    public bool FailRevoke { get; set; }
    public string NextToken { get; set; } = "tok/en+1";

    /// <summary>Simulates another request using the token between the check and the consume.</summary>
    public bool UsedConcurrently { get; set; }

    /// <summary>ActionTokens is down when the link is checked.</summary>
    public bool UnavailableAtCheck { get; set; }

    /// <summary>ActionTokens is down when the link is consumed (nothing was consumed).</summary>
    public bool UnavailableAtConsume { get; set; }

    /// <summary>The consume happened in ActionTokens, but its response never reached Identity.</summary>
    public bool LoseConsumeResponse { get; set; }

    /// <summary>The account stamp each issued token was bound to (null = none), newest last.</summary>
    public List<Guid?> IssuedStamps { get; } = [];

    /// <summary>The stamp a valid token carries; a token not listed has none.</summary>
    public Dictionary<(ActionTokenPurpose, string), Guid> Stamps { get; } = [];

    public Task<IssuedActionToken?> IssueAsync(ActionTokenPurpose purpose, Guid userId, Guid requestId, Guid? subjectStamp,
        CancellationToken cancellationToken)
    {
        if (Throttle) return Task.FromResult<IssuedActionToken?>(null);
        Issued.Add((purpose, userId, requestId));
        IssuedStamps.Add(subjectStamp);
        if (subjectStamp is { } stamp) Stamps[(purpose, NextToken)] = stamp;
        var lifetime = purpose == ActionTokenPurpose.PasswordReset ? TimeSpan.FromHours(1) : TimeSpan.FromHours(24);
        return Task.FromResult<IssuedActionToken?>(new IssuedActionToken(NextToken, DateTime.UtcNow + lifetime, lifetime));
    }

    public List<(ActionTokenPurpose Purpose, Guid UserId)> IssuedReusable { get; } = [];

    public Task<IssuedActionToken?> IssueReusableAsync(ActionTokenPurpose purpose, Guid userId, CancellationToken cancellationToken)
    {
        IssuedReusable.Add((purpose, userId));
        Valid[(purpose, NextToken)] = userId;
        return Task.FromResult<IssuedActionToken?>(new IssuedActionToken(NextToken, DateTime.UtcNow.AddDays(60), TimeSpan.FromDays(60)));
    }

    /// <summary>Purposes whose tokens survive consumption (reusable tokens).</summary>
    public HashSet<ActionTokenPurpose> Reusable { get; } = [ActionTokenPurpose.Unsubscribe];

    public Task<Guid?> CheckAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        Task.FromResult(Valid.TryGetValue((purpose, token), out var userId) ? userId : (Guid?)null);

    public Task<Guid?> ConsumeAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken)
    {
        if (UsedConcurrently) return Task.FromResult<Guid?>(null);
        if (Reusable.Contains(purpose))
            return Task.FromResult(Valid.TryGetValue((purpose, token), out var reusableUserId) ? reusableUserId : (Guid?)null);
        return Task.FromResult(Valid.Remove((purpose, token), out var userId) ? userId : (Guid?)null);
    }

    public async Task<StampedActionToken?> CheckStampedAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        UnavailableAtCheck ? throw new HttpRequestException("ActionTokens is down") :
        await CheckAsync(purpose, token, cancellationToken) is { } id
            ? new StampedActionToken(id, Stamps.TryGetValue((purpose, token), out var stamp) ? stamp : null)
            : null;

    public async Task<StampedActionToken?> ConsumeStampedAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken)
    {
        if (UnavailableAtConsume) throw new HttpRequestException("ActionTokens is down");
        var stamp = Stamps.TryGetValue((purpose, token), out var found) ? found : (Guid?)null;
        var consumed = await ConsumeAsync(purpose, token, cancellationToken);
        if (LoseConsumeResponse) throw new HttpRequestException("the response of ActionTokens was lost");
        return consumed is { } id ? new StampedActionToken(id, stamp) : null;
    }

    public Task RevokeAsync(ActionTokenPurpose purpose, Guid userId, CancellationToken cancellationToken)
    {
        if (FailRevoke) throw new HttpRequestException("ActionTokens is down");
        Revoked.Add((purpose, userId));
        return Task.CompletedTask;
    }
}

/// <summary>Messages "published" to the outbox; they count as sent only after <see cref="FakeUnitOfWork"/> or a repository saves.</summary>
internal sealed class FakeMessagePublisher : IMessagePublisher
{
    public List<object> Published { get; } = [];

    /// <summary>
    /// Behaves like the EF bus outbox: messages wait in <see cref="Pending"/> until the save that carries them succeeds
    /// (<see cref="Commit"/>) and are lost when it fails (<see cref="Discard"/>). Off by default: messages count as published at once.
    /// </summary>
    public bool Transactional { get; set; }

    public List<object> Pending { get; } = [];

    /// <summary>Transport message ids set by callers (<c>PublishAsync</c> with a message id), by message.</summary>
    public Dictionary<object, Guid> MessageIds { get; } = new(ReferenceEqualityComparer.Instance);

    public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class
    {
        (Transactional ? Pending : Published).Add(message);
        return Task.CompletedTask;
    }

    public Task PublishAsync<T>(T message, Guid messageId, CancellationToken cancellationToken) where T : class
    {
        MessageIds[message] = messageId;
        return PublishAsync(message, cancellationToken);
    }

    public void Commit()
    {
        Published.AddRange(Pending);
        Pending.Clear();
    }

    public void Discard() => Pending.Clear();
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    private bool _inTransaction;
    public int Saves { get; private set; }
    public int Commits { get; private set; }
    public int Rollbacks { get; private set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        if (_inTransaction)
        {
            await work(cancellationToken);
            return;
        }

        _inTransaction = true;
        try
        {
            await work(cancellationToken);
        }
        catch
        {
            Rollbacks++;
            throw;
        }
        finally
        {
            _inTransaction = false;
        }

        Commits++;
    }
}

internal sealed class FakePasswordManager : IPasswordManager
{
    public string Secure(string password) => $"hashed:{password}";

    public const string WrongPassword = "wrong-password";

    /// <summary>Called for every real password verification (the proof counts them).</summary>
    public Action? OnVerify { get; set; }

    public PasswordVerification Verify(string password, string? securedPassword)
    {
        OnVerify?.Invoke();
        return securedPassword is not null && password != WrongPassword ? PasswordVerification.Success : PasswordVerification.Failed;
    }
}

internal sealed class FakeAuthenticator : IAuthenticator
{
    public List<(Guid Id, string Role, Guid Stamp)> Issued { get; } = [];
    public List<Guid?> SessionIds { get; } = [];

    public JwtDto CreateToken(Guid id, string role, Guid accessStamp, IEnumerable<string> deniedModules, Guid? sessionId)
    {
        Issued.Add((id, role, accessStamp));
        SessionIds.Add(sessionId);
        return new JwtDto { AccessToken = $"jwt:{accessStamp}" };
    }
}

internal sealed class FakeHttpContextTokenService : IHttpContextTokenService
{
    public JwtDto? Cookie { get; private set; }
    public Guid? SignedInUserId { get; set; }
    public string? SessionStamp { get; set; }
    public Task<Guid?> AuthenticateAsync() => Task.FromResult(SignedInUserId);

    public Task<SessionToken?> ReadSessionAsync() =>
        Task.FromResult(SignedInUserId is { } id ? new SessionToken(id, SessionStamp) : null);

    /// <summary>The <c>browser_id</c> cookie the browser holds (set by the server or by the test; null = a browser that has none).</summary>
    public string? BrowserId { get; set; }

    public DateTime? BrowserIdExpiresAt { get; private set; }

    public int BrowserIdSets { get; private set; }

    public string? ReadBrowserId() => BrowserId;

    public void SetBrowserId(string value, DateTime expiresAt)
    {
        BrowserId = value;
        BrowserIdExpiresAt = expiresAt;
        BrowserIdSets++;
    }
    public void Set(JwtDto jwt) => Cookie = jwt;

    /// <summary>The refresh cookie the browser holds (set by the server or by the test).</summary>
    public string? RefreshToken { get; set; }

    /// <summary>End of the persistent refresh cookie; null = a browser-session cookie.</summary>
    public DateTime? RefreshExpiresAt { get; private set; }

    public int RefreshSets { get; private set; }

    public string? ReadRefreshToken() => RefreshToken;

    public void SetRefreshToken(string token, DateTime? expiresAt)
    {
        RefreshToken = token;
        RefreshExpiresAt = expiresAt;
        RefreshSets++;
    }

    public void Remove()
    {
        Cookie = null;
        RefreshToken = null;
        RefreshExpiresAt = null;
    }
}

internal sealed class FakePreferencesRepository : IUserPreferencesRepository
{
    public Dictionary<Guid, UserPreferences> Rows { get; } = [];
    public HashSet<Guid> Users { get; } = [];
    public int Saves { get; private set; }

    public Task<UserPreferences?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.GetValueOrDefault(userId));

    public Task<bool> UserExistsAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Users.Contains(userId));

    public Task SaveAsync(UserPreferences preferences, CancellationToken cancellationToken)
    {
        Rows[preferences.UserId] = preferences;
        Saves++;
        return Task.CompletedTask;
    }
}

internal sealed class FakeRequestLanguage(UserLanguage? language = null) : IRequestLanguage
{
    public UserLanguage? Get() => language;
}

internal sealed class FakeRoleRepository : IRoleRepository
{
    public Task<Role> GetDefaultRoleAsync(CancellationToken cancellationToken) => Task.FromResult(new Role("User"));
}
