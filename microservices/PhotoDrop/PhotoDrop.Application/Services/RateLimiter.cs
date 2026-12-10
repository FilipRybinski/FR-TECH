using PhotoDrop.Application.Abstractions;
using PhotoDrop.Core.Exceptions;

namespace PhotoDrop.Application.Services;

/// <summary>
/// Fixed-window limits on public endpoints (§ 5.2), shared by all instances through the cache. Counters keep only a
/// hash-free bucket name (IP, code, device) and expire with their window: no IP is stored anywhere else.
/// </summary>
public sealed class RateLimiter(IPhotoDropCache cache)
{
    /// <summary>Counts a hit; 429 <c>TOO_MANY_ATTEMPTS</c> with <c>Retry-After</c> once <paramref name="limit"/> is passed.</summary>
    public async Task HitAsync(string bucket, int limit, TimeSpan window, CancellationToken cancellationToken)
    {
        var (count, left) = await cache.IncrementAsync(CacheKeys.Rate(bucket), window, cancellationToken);
        if (count > limit)
        {
            throw new TooManyAttemptsException(left > TimeSpan.Zero ? left : window);
        }
    }

    /// <summary>Hits counted so far in the current window and the time left of it, without counting.</summary>
    public Task<(long Count, TimeSpan TimeLeft)> PeekAsync(string bucket, CancellationToken cancellationToken) =>
        cache.PeekAsync(CacheKeys.Rate(bucket), cancellationToken);

    /// <summary>Counts a hit without enforcing the limit (failed PIN attempts); returns the new count.</summary>
    public async Task<long> CountAsync(string bucket, TimeSpan window, CancellationToken cancellationToken) =>
        (await cache.IncrementAsync(CacheKeys.Rate(bucket), window, cancellationToken)).Count;

    public Task ResetAsync(string bucket, CancellationToken cancellationToken) => cache.RemoveAsync(CacheKeys.Rate(bucket), cancellationToken);
}
