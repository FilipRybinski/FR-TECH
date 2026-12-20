using Shared.Infrastructure.Documentation;
using Identity.Core.Resources;
using Shared.Infrastructure.Localization;
using Identity.Infrastructure.Authorization;
using Identity.Infrastructure.Clients;
using Identity.Application.Services;
using Identity.Infrastructure.DAL;
using Identity.Infrastructure.Http;
using Identity.Infrastructure.Messaging;
using Identity.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shared.Infrastructure;
using Shared.Infrastructure.Access;
using Identity.Core.Configuration;
using Identity.Infrastructure.Admin;

namespace Identity.Infrastructure;

public static class Extensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddPostgres(configuration);
        services.AddSecurity();
        services.AddAuth();
        services.AddHttpContextAccessor();
        services.AddScoped<IRequestLanguage, RequestLanguage>();
        services.AddClients(configuration);
        services.AddMessaging(configuration);
        services.Configure<AdministrationConfiguration>(configuration.GetSection(nameof(AdministrationConfiguration)));
        services.AddRuntimeHostedService<DeletedAccountsPurgeService>();
        services.AddRuntimeHostedService<ExpiredBlocksService>();
        services.AddRuntimeHostedService<TwoFactorDisableService>();
        services.Configure<RefreshTokenConfiguration>(configuration.GetSection(nameof(RefreshTokenConfiguration)));
        services.Configure<AdminContactConfiguration>(configuration.GetSection(nameof(AdminContactConfiguration)));
        services.Configure<TwoFactorConfiguration>(configuration.GetSection(nameof(TwoFactorConfiguration)));
        services.Configure<TwoFactorDisableConfiguration>(configuration.GetSection(nameof(TwoFactorDisableConfiguration)));
        services.Configure<SignInThrottlingConfiguration>(configuration.GetSection(nameof(SignInThrottlingConfiguration)));
        services.Configure<SignInCodeConfiguration>(configuration.GetSection(nameof(SignInCodeConfiguration)));
        services.Configure<SignUpLimitsConfiguration>(configuration.GetSection(nameof(SignUpLimitsConfiguration)));
        services.AddRuntimeHostedService<SessionCleanupService>();
        // Identity reads recent access changes from its own database (registered before the default HTTP source).
        services.AddScoped<IAccessChangesSource, DatabaseAccessChangesSource>();
        services.AddAccessRevocation();
        services.AddSharedInfrastructure(configuration);
        services.AddMessages(IdentityMessages.ResourceManager);
        
        return services;
    }
    
}