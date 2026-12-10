using System.Security.Claims;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Localization;
using Shared.Core.Access;
using Shared.Core.Localization;
using Shared.Core.Policies;
using Shared.Infrastructure.Access;

namespace Notification.Infrastructure.Realtime;

internal sealed class NotificationStream(NotificationStreams streams, IAccessStampRegistry access, TimeProvider time)
{
    public const string Path = "/Notification/hub";
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public async Task WriteAsync(HttpContext context)
    {
        var auth = await context.AuthenticateAsync(AuthPolicies.External);
        var remaining = auth.Properties?.ExpiresUtc - time.GetUtcNow();
        Guid? userId = auth.Succeeded && remaining > TimeSpan.Zero
            && Guid.TryParse(auth.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id : null;
        var stamp = auth.Principal?.FindFirstValue(AccessClaims.AccessStamp);
        var requested = context.Request.Query["lang"].ToString();
        var language = SupportedLanguages.Normalize(string.IsNullOrWhiteSpace(requested)
            ? context.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture.Name
            : requested);

        using var lifetime = new CancellationTokenSource(userId is null ? Timeout.InfiniteTimeSpan : remaining!.Value, time);
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, context.RequestAborted);
        using var subscription = streams.Subscribe(language, userId);

        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache, no-store, no-transform";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        try
        {
            await context.Response.WriteAsync(": connected\n\n", connection.Token);
            while (userId is null || access.IsCurrent(userId.Value, stamp))
            {
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(connection.Token);
                heartbeat.CancelAfter(HeartbeatInterval);
                string frame;
                try
                {
                    frame = await subscription.Reader.ReadAsync(heartbeat.Token);
                }
                catch (OperationCanceledException) when (!connection.IsCancellationRequested)
                {
                    frame = ": heartbeat\n\n";
                }

                if (userId is { } currentId && !access.IsCurrent(currentId, stamp)) break;
                await context.Response.WriteAsync(frame, connection.Token);
            }
        }
        catch (OperationCanceledException) when (connection.IsCancellationRequested)
        {
            // The browser disconnected or its authenticated session expired.
        }
        catch (ChannelClosedException)
        {
            // A slow connection reconnects and reloads the bell from the HTTP API.
        }
    }
}
