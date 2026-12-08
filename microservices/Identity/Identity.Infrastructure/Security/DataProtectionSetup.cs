using Identity.Infrastructure.DAL.Context;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.Infrastructure.Security;

public static class DataProtectionSetup
{
    /// <summary>
    /// Keys in <c>GoogleLoginConfiguration:KeyDirectory</c> when set (a mounted volume), otherwise in Identity's database:
    /// encrypted TOTP secrets (D-U5) must stay readable after a restart, a new container or on another instance.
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
        }

        return services;
    }
}
