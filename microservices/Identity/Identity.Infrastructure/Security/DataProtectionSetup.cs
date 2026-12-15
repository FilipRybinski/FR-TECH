using Identity.Infrastructure.DAL.Context;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.Security;

public static class DataProtectionSetup
{
    /// <summary>
    /// Keys in <c>GoogleLoginConfiguration:KeyDirectory</c> when set (a mounted volume), otherwise in Identity's database:
    /// encrypted TOTP secrets (D-U5) must stay readable after a restart, a new container or on another instance.
    /// Production sets the directory so that the keys live outside the database that holds the encrypted data
    /// (a copy of the database alone must not be enough to read the secrets); without it a warning is logged at start.
    /// </summary>
    public static IServiceCollection AddIdentityDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var dataProtection = services.AddDataProtection().SetApplicationName("FrTech.Identity");
        if (configuration["GoogleLoginConfiguration:KeyDirectory"] is { Length: > 0 } keyDirectory)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
        }
        else
        {
            dataProtection.PersistKeysToDbContext<IdentityDbContext>();
            services.AddHostedService<KeyLocationWarning>();
        }

        return services;
    }

    private sealed class KeyLocationWarning(IHostEnvironment environment, ILogger<KeyLocationWarning> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (!environment.IsDevelopment())
            {
                logger.LogWarning(
                    "Data Protection keys are stored in the Identity database. Set GoogleLoginConfiguration:KeyDirectory "
                    + "to a persistent volume outside the database so that a database copy cannot reveal encrypted secrets.");
            }

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
