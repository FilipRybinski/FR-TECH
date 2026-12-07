using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public interface IDashboardLayoutRepository
{
    /// <summary>Layout of a user, tracked for <see cref="SaveAsync"/>; null when nothing was saved.</summary>
    Task<DashboardLayout?> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts a new layout or saves the changes of a tracked one. Returns false when another request saved
    /// a layout for the same user in the meantime (version conflict).
    /// </summary>
    Task<bool> SaveAsync(DashboardLayout layout, CancellationToken cancellationToken);
}
