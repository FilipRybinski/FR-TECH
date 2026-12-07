using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public interface IGoogleAccountRepository
{
    Task<_Identity?> FindAsync(string subject, CancellationToken cancellationToken);
    Task<bool> LinkAsync(Guid userId, string subject, CancellationToken cancellationToken);
}
