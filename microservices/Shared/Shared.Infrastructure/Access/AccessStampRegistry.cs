using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Shared.Core.Access;
using Shared.Core.Configuration;

namespace Shared.Infrastructure.Access;

/// <summary>
/// The newest access stamp per user, known to this instance. Users without an entry have had no access change within
/// the token lifetime, so any valid token of theirs is current.
/// </summary>
public interface IAccessStampRegistry
{
    /// <summary>Records a change; an older change than the one already known is ignored (messages may arrive out of order).</summary>
    void Apply(UserAccessChanged change);

    /// <summary>False when the user's access changed after the token with <paramref name="tokenStamp"/> was issued.</summary>
    bool IsCurrent(Guid userId, string? tokenStamp);
}

internal sealed class AccessStampRegistry(IOptions<ExternalAuthorizationConfiguration> options, TimeProvider timeProvider)
    : IAccessStampRegistry
{
    private readonly ConcurrentDictionary<Guid, UserAccessChanged> _changes = new();
    private readonly TimeSpan _tokenLifetime = options.Value.TokenLifetime;

    public void Apply(UserAccessChanged change)
    {
        _changes.AddOrUpdate(change.UserId, change, (_, known) => known.ChangedAt > change.ChangedAt ? known : change);
        Prune();
    }

    public bool IsCurrent(Guid userId, string? tokenStamp)
    {
        if (!_changes.TryGetValue(userId, out var change))
        {
            return true;
        }

        // Tokens from before stamps existed carry none: they predate the change, so they are stale too.
        return Guid.TryParse(tokenStamp, out var stamp) && stamp == change.AccessStamp;
    }

    /// <summary>
    /// A token issued before a change expires at most one token lifetime after it, so older entries protect nothing.
    /// </summary>
    private void Prune()
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime - _tokenLifetime;
        foreach (var (userId, change) in _changes)
        {
            if (change.ChangedAt < cutoff)
            {
                _changes.TryRemove(new KeyValuePair<Guid, UserAccessChanged>(userId, change));
            }
        }
    }
}
