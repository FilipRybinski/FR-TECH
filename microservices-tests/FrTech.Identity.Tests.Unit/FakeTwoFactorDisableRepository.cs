using Identity.Core.Entities;
using Identity.Core.Repositories;

namespace FrTech.Identity.Tests.Unit;

/// <summary>In-memory requests and links with the rules of the SQL (one pending request per account).</summary>
internal sealed class FakeTwoFactorDisableRepository : ITwoFactorDisableRepository
{
    public List<TwoFactorDisableRequest> Requests { get; } = [];
    public List<TwoFactorDisableLink> Links { get; } = [];

    public Task<TwoFactorDisableRequest?> GetPendingAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Requests.FirstOrDefault(r => r.UserId == userId && r.IsPending));

    public Task<TwoFactorDisableRequest?> PeekPendingAsync(Guid userId, CancellationToken cancellationToken) =>
        GetPendingAsync(userId, cancellationToken);

    public Task<TwoFactorDisableRequest?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Requests.FirstOrDefault(r => r.Id == id));

    public void Add(TwoFactorDisableRequest request)
    {
        if (Requests.Any(r => r.UserId == request.UserId && r.IsPending))
        {
            throw new InvalidOperationException("UX_TwoFactorDisableRequests_Pending");
        }

        Requests.Add(request);
    }

    public void Add(TwoFactorDisableLink link) => Links.Add(link);

    public Task<DateTime?> LastCancelledAtAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Requests.Where(r => r.UserId == userId && r.CancelledAt != null).Max(r => r.CancelledAt));

    public Task<IReadOnlyList<DateTime>> CreatedSinceAsync(Guid userId, DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DateTime>>(Requests.Where(r => r.UserId == userId && r.CreatedAt >= since)
            .Select(r => r.CreatedAt).Order().ToList());

    public Task<DateTime?> LastProofLinkAtAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Links.Where(l => l.UserId == userId && l.Kind == TwoFactorDisableLinkKind.MailboxProof).Max(l => (DateTime?)l.CreatedAt));

    public Task<TwoFactorDisableLink?> PeekLinkByHashAsync(byte[] secretHash, CancellationToken cancellationToken) =>
        Task.FromResult(Links.FirstOrDefault(l => l.SecretHash != null && l.SecretHash.AsSpan().SequenceEqual(secretHash)));

    public Task<TwoFactorDisableLink?> GetLinkAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Links.FirstOrDefault(l => l.Id == id));

    public Task<bool> CancelPendingAsync(Guid userId, string reason, DateTime now, CancellationToken cancellationToken)
    {
        var pending = Requests.FirstOrDefault(r => r.UserId == userId && r.IsPending);
        pending?.Cancel(reason, now);
        return Task.FromResult(pending is not null);
    }

    public Task<IReadOnlyList<Guid>> GetDueUserIdsAsync(DateTime now, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Requests.Where(r => r.IsPending
                && (r.DeadlineAt <= now || (r.HalfReminderSentAt == null && r.HalfReminderAt <= now)
                    || (r.FinalReminderSentAt == null && r.FinalReminderAt <= now)))
            .OrderBy(r => r.DeadlineAt).Take(take).Select(r => r.UserId).ToList());

    public Task<int> DeleteStaleLinksAsync(DateTime before, CancellationToken cancellationToken) =>
        Task.FromResult(Links.RemoveAll(l => (l.ExpiresAt ?? l.CreatedAt) < before));
}
