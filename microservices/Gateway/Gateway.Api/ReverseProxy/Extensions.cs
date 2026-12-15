using Gateway.Api.Caching;
using Gateway.Api.CORS;
using Gateway.Api.Security;

namespace Gateway.Api.ReverseProxy;

internal static class Extensions
{
    public static IServiceCollection AddReverseProxy(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddEdgeSecurity(configuration);
        services.AddCORS(configuration);
        services.AddGatewayCache(configuration);
        services.AddReverseProxy()
            .LoadFromConfig(configuration.GetSection("ReverseProxy"));
        
        return services;
    }
    
    public static WebApplication UseReverseProxy(this WebApplication app)
    {
        app.UseEdgeSecurity();
        app.UseInternalPathBlocker();
        app.UseClosedPathBlocker();
        app.UseCORS();
        app.UseGatewayCache();
        app.MapReverseProxy();

        return app;
    }
}
