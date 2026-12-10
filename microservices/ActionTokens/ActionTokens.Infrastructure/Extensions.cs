using Shared.Infrastructure.Documentation;
using ActionTokens.Core.Configuration;
using ActionTokens.Core.Repositories;
using ActionTokens.Infrastructure.Cleanup;
using ActionTokens.Infrastructure.DAL.Context;
using ActionTokens.Infrastructure.DAL.Initializer;
using ActionTokens.Infrastructure.DAL.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Infrastructure;
using Shared.Infrastructure.DAL;

namespace ActionTokens.Infrastructure;

public static class Extensions
{
    public static IServiceCollection AddActionTokensInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ActionTokensConfiguration>(configuration.GetSection(nameof(ActionTokensConfiguration)));
        services.RegisterPostgres<ActionTokensDbContext>(configuration);
        services.AddScoped<IActionTokenRepository, PostgresActionTokenRepository>();
        services.AddRuntimeHostedService<DatabaseInitializer>();
        services.AddRuntimeHostedService<ExpiredTokensCleanup>();
        services.AddSharedInfrastructure(configuration);
        return services;
    }
}
