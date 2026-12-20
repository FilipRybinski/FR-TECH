using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public interface IGoogleLinkRepository
{
    /// <summary>Saves a new request and forgets the account's earlier ones (one waiting request per account).</summary>
    Task AddAsync(GoogleLinkRequest request, DateTime now, CancellationToken cancellationToken);

    Task<GoogleLinkRequest?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Uses the request up; false when it was already used (the only writer of <c>UsedAt</c>, so one caller wins).</summary>
    Task<bool> TryUseAsync(Guid id, DateTime now, CancellationToken cancellationToken);
}
