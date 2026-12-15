using System.Collections.Concurrent;
using System.Globalization;
using PhotoDrop.Application.Abstractions;
using StackExchange.Redis;

namespace PhotoDrop.Infrastructure.Caching;

/// <summary>Shared by all instances: OAuth states, access tokens, test and upload state, rate limit counters.</summary>
internal sealed class RedisPhotoDropCache(IConnectionMultiplexer redis) : IPhotoDropCache
{
    private const string Prefix = "photodrop:";

    private IDatabase Db => redis.GetDatabase();

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken) => await Db.StringGetAsync(Prefix + key);

    public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken) =>
        Db.StringSetAsync(Prefix + key, value, ttl);

    public Task RemoveAsync(string key, CancellationToken cancellationToken) => Db.KeyDeleteAsync(Prefix + key);

    public async Task<string?> TakeAsync(string key, CancellationToken cancellationToken) => await Db.StringGetDeleteAsync(Prefix + key);

    public async Task<(long Count, TimeSpan TimeLeft)> IncrementAsync(string key, TimeSpan window, CancellationToken cancellationToken)
    {
        var db = Db;
        var count = await db.StringIncrementAsync(Prefix + key);
        if (count == 1)
        {
            await db.KeyExpireAsync(Prefix + key, window);
            return (count, window);
        }

        var ttl = await db.KeyTimeToLiveAsync(Prefix + key);
        if (ttl is null)
        {
            // The expiry was lost (crash between INCR and EXPIRE): set it again so the counter cannot stick forever.
            await db.KeyExpireAsync(Prefix + key, window);
        }

        return (count, ttl ?? window);
    }

    public async Task<(long Count, TimeSpan TimeLeft)> PeekAsync(string key, CancellationToken cancellationToken)
    {
        var db = Db;
        var value = await db.StringGetAsync(Prefix + key);
        if (!value.HasValue || !long.TryParse(value.ToString(), out var count))
        {
            return (0, TimeSpan.Zero);
        }

        return (count, await db.KeyTimeToLiveAsync(Prefix + key) ?? TimeSpan.Zero);
    }
}

/// <summary>One instance only (development, a single container): same behaviour in memory.</summary>
internal sealed class MemoryPhotoDropCache(TimeProvider timeProvider) : IPhotoDropCache
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    private DateTimeOffset Now => timeProvider.GetUtcNow();

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Live(key)?.Value);

    public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken)
    {
        _entries[key] = new Entry(value, Now + ttl);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        _entries.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<string?> TakeAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(_entries.TryRemove(key, out var entry) && entry.ExpiresAt > Now ? entry.Value : null);

    public Task<(long Count, TimeSpan TimeLeft)> IncrementAsync(string key, TimeSpan window, CancellationToken cancellationToken)
    {
        var now = Now;
        var entry = _entries.AddOrUpdate(key,
            _ => new Entry("1", now + window),
            (_, old) => old.ExpiresAt <= now
                ? new Entry("1", now + window)
                : old with { Value = (long.Parse(old.Value, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture) });
        return Task.FromResult((long.Parse(entry.Value, CultureInfo.InvariantCulture), entry.ExpiresAt - now));
    }

    public Task<(long Count, TimeSpan TimeLeft)> PeekAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Live(key) is { } entry && long.TryParse(entry.Value, out var count)
            ? (count, entry.ExpiresAt - Now)
            : (0L, TimeSpan.Zero));

    private Entry? Live(string key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return null;
        }

        if (entry.ExpiresAt > Now)
        {
            return entry;
        }

        _entries.TryRemove(key, out _);
        return null;
    }

    private sealed record Entry(string Value, DateTimeOffset ExpiresAt);
}
