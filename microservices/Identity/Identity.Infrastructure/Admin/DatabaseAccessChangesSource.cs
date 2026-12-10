using Identity.Core.Repositories;
using Shared.Core.Access;
using Shared.Infrastructure.Access;

namespace Identity.Infrastructure.Admin;

/// <summary>Identity owns the stamps: it reads recent changes from its own database instead of calling itself.</summary>
internal sealed class DatabaseAccessChangesSource(IAdminUserRepository repository) : IAccessChangesSource
{
    public Task<IReadOnlyList<UserAccessChanged>> GetSinceAsync(DateTime since, CancellationToken cancellationToken) =>
        repository.GetAccessChangesSinceAsync(since, cancellationToken);
}
