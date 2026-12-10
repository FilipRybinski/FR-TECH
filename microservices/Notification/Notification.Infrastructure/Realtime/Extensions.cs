using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Notification.Infrastructure.Realtime;

public static class Extensions
{
    internal static IServiceCollection AddRealtime(this IServiceCollection services) =>
        services.AddSingleton<NotificationStreams>().AddScoped<NotificationStream>();

    public static WebApplication MapNotificationStream(this WebApplication app)
    {
        app.MapGet(NotificationStream.Path, (HttpContext context, NotificationStream stream) => stream.WriteAsync(context))
            .AllowAnonymous()
            .ExcludeFromDescription();
        return app;
    }
}
