using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public interface IGoogleAccountRepository
{
    /// <summary>The account connected to the Google id, including one the user deleted themselves (signing in restores it).</summary>
    Task<_Identity?> FindAsync(string subject, CancellationToken cancellationToken);

    /// <summary>Connects the Google id (and remembers its address, D-U6); false when it belongs to another account.</summary>
    Task<bool> LinkAsync(Guid userId, string subject, string email, DateTime now, CancellationToken cancellationToken);
}
