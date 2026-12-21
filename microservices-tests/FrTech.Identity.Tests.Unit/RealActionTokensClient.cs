using ActionTokens.Application.Handlers;
using ActionTokens.Contracts;
using ActionTokens.Core.Configuration;
using ActionTokens.Core.Entities;
using ActionTokens.Core.Exceptions;
using ActionTokens.Core.Repositories;
using Identity.Application.Services;
using Microsoft.Extensions.Options;

namespace FrTech.Identity.Tests.Unit;

/// <summary>
/// <see cref="IActionTokensClient"/> over the real ActionTokens handlers and an in-memory store, with no gRPC hop. Unlike
/// <see cref="FakeActionTokensClient"/> it knows only the tokens it issued, by the same hash, purpose and usability rules, and it turns
/// <see cref="InvalidActionTokenException"/> into null like the gRPC client does. Every check and consume is recorded (never the token).
/// </summary>
internal sealed class RealActionTokensClient : IActionTokensClient
{
    private readonly IssueActionTokenHandler _issue;
    private readonly CheckActionTokenHandler _check;
    private readonly ConsumeActionTokenHandler _consume;
    private readonly RevokeActionTokensHandler _revoke;

    public RealActionTokensClient()
    {
        var clock = TimeProvider.System;
        _issue = new IssueActionTokenHandler(Store, Options.Create(new ActionTokensConfiguration()), clock);
        _check = new CheckActionTokenHandler(Store, clock);
        _consume = new ConsumeActionTokenHandler(Store, clock);
        _revoke = new RevokeActionTokensHandler(Store, clock);
    }

    public TokenStore Store { get; } = new();

    /// <summary>Each check: the purpose and whether the token was refused (true = null result).</summary>
    public List<(ActionTokenPurpose Purpose, bool Refused)> Checks { get; } = [];

    /// <summary>Each consume: the purpose and whether the token was refused (true = null result).</summary>
    public List<(ActionTokenPurpose Purpose, bool Refused)> Consumes { get; } = [];

    public int Calls => Checks.Count + Consumes.Count;

    public async Task<IssuedActionToken?> IssueAsync(ActionTokenPurpose purpose, Guid userId, Guid requestId, Guid? subjectStamp,
        CancellationToken cancellationToken) =>
        await _issue.HandleAsync(new IssueActionToken(purpose, userId, RequestId: requestId, SubjectStamp: subjectStamp), cancellationToken);

    public async Task<IssuedActionToken?> IssueReusableAsync(ActionTokenPurpose purpose, Guid userId, CancellationToken cancellationToken) =>
        await _issue.HandleAsync(new IssueActionToken(purpose, userId, MaxUses: null, RevokePrevious: false), cancellationToken);

    public async Task<Guid?> CheckAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        (await CheckStampedAsync(purpose, token, cancellationToken))?.SubjectId;

    public async Task<Guid?> ConsumeAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken) =>
        (await ConsumeStampedAsync(purpose, token, cancellationToken))?.SubjectId;

    public async Task<StampedActionToken?> CheckStampedAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken)
    {
        StampedActionToken? result = null;
        try
        {
            var found = await _check.HandleAsync(new CheckActionToken(purpose, token), cancellationToken);
            result = new StampedActionToken(found.SubjectId, found.SubjectStamp);
        }
        catch (InvalidActionTokenException)
        {
        }

        Checks.Add((purpose, result is null));
        return result;
    }

    public async Task<StampedActionToken?> ConsumeStampedAsync(ActionTokenPurpose purpose, string token, CancellationToken cancellationToken)
    {
        StampedActionToken? result = null;
        try
        {
            var used = await _consume.HandleAsync(new ConsumeActionToken(purpose, token), cancellationToken);
            result = new StampedActionToken(used.SubjectId, used.SubjectStamp);
        }
        catch (InvalidActionTokenException)
        {
        }

        Consumes.Add((purpose, result is null));
        return result;
    }

    public Task RevokeAsync(ActionTokenPurpose purpose, Guid userId, CancellationToken cancellationToken) =>
        _revoke.HandleAsync(new RevokeActionTokens(purpose, userId), cancellationToken);

    /// <summary>Same rules as the Postgres repository (token hash, purpose, usable), on a list.</summary>
    internal sealed class TokenStore : IActionTokenRepository
    {
        public List<ActionToken> Tokens { get; } = [];

        public Task AddAsync(ActionToken token, CancellationToken cancellationToken)
        {
            Tokens.Add(token);
            return Task.CompletedTask;
        }

        public Task<DateTime?> GetLastIssuedAtAsync(ActionTokenPurpose purpose, Guid subjectId, Guid? excludingRequestId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Tokens
                .Where(t => t.Purpose == purpose && t.SubjectId == subjectId)
                .Where(t => excludingRequestId is null || t.RequestId != excludingRequestId)
                .Max(t => (DateTime?)t.CreatedAt));

        public Task<(Guid SubjectId, DateTime ExpiresAt, Guid? SubjectStamp)?> FindUsableAsync(ActionTokenPurpose purpose, string tokenHash,
            DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(Tokens.SingleOrDefault(t => t.TokenHash == tokenHash && t.Purpose == purpose && t.IsUsable(now)) is { } token
                ? (token.SubjectId, token.ExpiresAt, token.SubjectStamp)
                : ((Guid, DateTime, Guid?)?)null);

        public Task RevokeAsync(ActionTokenPurpose purpose, Guid subjectId, DateTime now, CancellationToken cancellationToken)
        {
            foreach (var token in Tokens.Where(t => t.Purpose == purpose && t.SubjectId == subjectId && t.RevokedAt == null && t.ExpiresAt > now))
            {
                typeof(ActionToken).GetProperty(nameof(ActionToken.RevokedAt))!.SetValue(token, now);
            }

            return Task.CompletedTask;
        }

        public Task<(Guid SubjectId, Guid? SubjectStamp)?> TryConsumeAsync(ActionTokenPurpose purpose, string tokenHash, DateTime now,
            CancellationToken cancellationToken)
        {
            var token = Tokens.SingleOrDefault(t => t.TokenHash == tokenHash && t.Purpose == purpose && t.IsUsable(now));
            if (token is null) return Task.FromResult<(Guid, Guid?)?>(null);

            typeof(ActionToken).GetProperty(nameof(ActionToken.UseCount))!.SetValue(token, token.UseCount + 1);
            return Task.FromResult<(Guid, Guid?)?>((token.SubjectId, token.SubjectStamp));
        }

        public Task<int> DeleteExpiredAsync(DateTime expiredBefore, CancellationToken cancellationToken) =>
            Task.FromResult(Tokens.RemoveAll(t => t.ExpiresAt < expiredBefore));
    }
}
