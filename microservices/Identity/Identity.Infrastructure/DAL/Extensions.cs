using Shared.Infrastructure.Documentation;
using Identity.Application.Services;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Identity.Infrastructure.DAL.Initializer;
using Identity.Infrastructure.DAL.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Infrastructure.DAL;

namespace Identity.Infrastructure.DAL;

internal static class Extensions
{
    public static IServiceCollection AddPostgres(this IServiceCollection services, IConfiguration configuration)
    {
        services.RegisterPostgres<IdentityDbContext>(configuration);
        services.AddRuntimeHostedService<DatabaseInitializer>();
        services.AddScoped<IUserIdentityRepository, PostgresUserIdentityRepository>();
        services.AddScoped<IAccountRepository, PostgresAccountRepository>();
        services.AddScoped<IGoogleAccountRepository, PostgresGoogleAccountRepository>();
        services.AddScoped<IGoogleLinkRepository, PostgresGoogleLinkRepository>();
        services.AddScoped<IRoleRepository, PostgresRoleRepository>();
        services.AddScoped<IUserPreferencesRepository, PostgresUserPreferencesRepository>();
        services.AddScoped<IAdminUserRepository, PostgresAdminUserRepository>();
        services.AddScoped<IDashboardLayoutRepository, PostgresDashboardLayoutRepository>();
        services.AddScoped<IRefreshTokenRepository, PostgresRefreshTokenRepository>();
        services.AddScoped<IUserSessionRepository, PostgresUserSessionRepository>();
        services.AddScoped<IKnownBrowserRepository, PostgresKnownBrowserRepository>();
        services.AddScoped<ISignInAttemptRepository, PostgresSignInAttemptRepository>();
        services.AddScoped<ISignUpTicketRepository, PostgresSignUpTicketRepository>();
        services.AddScoped<ISignUpCounterRepository, PostgresSignUpCounterRepository>();
        services.AddScoped<IEmailSignInCodeRepository, PostgresEmailSignInCodeRepository>();
        services.AddScoped<ITwoFactorDisableRepository, PostgresTwoFactorDisableRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        return services;
    }
}