using Shared.Core.Configuration;
using Shared.Infrastructure;

namespace Gateway.Api.CORS;

internal static class Extensions
{
    private static CorsConfiguration corsConfiguration = new();

    public static IServiceCollection AddCORS(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CorsConfiguration>(configuration.GetRequiredSection(nameof(CorsConfiguration)));
        corsConfiguration = configuration.GetOptions<CorsConfiguration>(nameof(CorsConfiguration));

        return services;
    }

    public static WebApplication UseCORS(this WebApplication app)
    {
        var origins = (corsConfiguration.ConnectionUrls ?? [])
            .Select(NormalizeOrigin)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Exact match only: a prefix match let "https://localhost.attacker.example" pass as "https://localhost",
        // with credentials (cookies) allowed.
        app.UseCors(x => x
            .SetIsOriginAllowed(origin => IsAllowedOrigin(origins, origin))
            .AllowAnyHeader()
            .WithMethods(corsConfiguration.AllowedMethods ?? [])
            .AllowCredentials());

        return app;
    }

    internal static bool IsAllowedOrigin(IReadOnlySet<string> allowed, string? origin) =>
        !string.IsNullOrEmpty(origin) && allowed.Contains(NormalizeOrigin(origin));

    private static string NormalizeOrigin(string origin) => origin.Trim().TrimEnd('/');
}
