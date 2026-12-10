using Shared.Infrastructure.Documentation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mailer.Infrastructure.DAL.Context;
using Mailer.Infrastructure.DAL.Initializer;
using Shared.Infrastructure.DAL;

namespace Mailer.Infrastructure.DAL;

internal static class Extensions
{
    public static IServiceCollection AddPostgres(this IServiceCollection services, IConfiguration configuration)
    {
        services.RegisterPostgres<MailerDbContext>(configuration);
        services.AddRuntimeHostedService<DatabaseInitializer>();
        return services;
    }
}