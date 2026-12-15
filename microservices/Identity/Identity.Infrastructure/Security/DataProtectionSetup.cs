using Identity.Infrastructure.DAL.Context;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shared.Infrastructure.Documentation;

namespace Identity.Infrastructure.Security;

public static class DataProtectionSetup
{
    /// <summary>
    /// Keys in <c>GoogleLoginConfiguration:KeyDirectory</c> when set (a mounted volume), otherwise in Identity's database:
    /// encrypted TOTP secrets (D-U5) must stay readable after a restart, a new container or on another instance.
    /// Production requires an external key directory. The document generator only reads the API contract.
    /// </summary>
    public static IServiceCollection AddIdentityDataProtection(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        var dataProtection = services.AddDataProtection().SetApplicationName("FrTech.Identity");
        const string directoryKey = "GoogleLoginConfiguration:KeyDirectory";
        var keyDirectory = configuration[directoryKey];
        if (!string.IsNullOrWhiteSpace(keyDirectory))
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
        }
        else
        {
            if (environment.IsProduction() && !DocumentGeneration.IsRunning)
            {
                throw new InvalidOperationException($"{directoryKey} must point to a persistent key directory outside the Identity database in Production.");
            }

            dataProtection.PersistKeysToDbContext<IdentityDbContext>();
        }

        return services;
    }
}
