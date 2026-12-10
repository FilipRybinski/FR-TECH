using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Notification.Infrastructure.Realtime;

/// <summary>Fans out events on this instance. Each client owns a bounded queue.</summary>
internal sealed class NotificationStreams(IOptions<JsonOptions> jsonOptions)
{
    private readonly Dictionary<(string Language, Guid? UserId), HashSet<Subscription>> _groups = [];
    private readonly Lock _gate = new();

    public Subscription Subscribe(string language, Guid? userId)
    {
        var subscription = new Subscription(this, language, userId);
        lock (_gate)
        {
            Join((language, null));
            if (userId is not null) Join((language, userId));
        }
        return subscription;

        void Join((string Language, Guid? UserId) key)
        {
            if (!_groups.TryGetValue(key, out var group))
            {
                group = [];
                _groups.Add(key, group);
            }
            group.Add(subscription);
        }
    }

    public void Publish<T>(string language, Guid? userId, string name, T payload)
    {
        lock (_gate)
        {
            if (!_groups.TryGetValue((language, userId), out var group)) return;
            var frame = $"event: {name}\ndata: {JsonSerializer.Serialize(payload, jsonOptions.Value.SerializerOptions)}\n\n";
            foreach (var subscription in group)
            {
                if (!subscription.Queue.Writer.TryWrite(frame)) subscription.Queue.Writer.TryComplete();
            }
        }
    }

    public sealed class Subscription(NotificationStreams owner, string language, Guid? userId) : IDisposable
    {
        internal Channel<string> Queue { get; } = Channel.CreateBounded<string>(new BoundedChannelOptions(32)
        {
            SingleReader = true,
        });

        public ChannelReader<string> Reader => Queue.Reader;

        public void Dispose()
        {
            lock (owner._gate)
            {
                Leave((language, null));
                if (userId is not null) Leave((language, userId));
                Queue.Writer.TryComplete();
            }
        }

        private void Leave((string Language, Guid? UserId) key)
        {
            if (!owner._groups.TryGetValue(key, out var group)) return;
            group.Remove(this);
            if (group.Count == 0) owner._groups.Remove(key);
        }
    }
}
