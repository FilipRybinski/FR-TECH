using Identity.Core.Configuration;
using Identity.Core.Dictionary;
using Identity.Core.Entities;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure.DAL.Initializer;

internal sealed class DatabaseInitializer(
    IServiceProvider serviceProvider,
    IOptions<AdministrationConfiguration> options,
    TimeProvider timeProvider,
    ILogger<DatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken);

        var existing = await dbContext.Roles.Select(r => r.Name).ToListAsync(cancellationToken);
        var missing = UserRoleDictionary.All.Except(existing).Select(name => new Role(name)).ToList();
        if (missing.Count > 0)
        {
            dbContext.Roles.AddRange(missing);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await PromoteBootstrapAdministratorsAsync(dbContext, cancellationToken);
    }

    /// <summary>
    /// The first administrator cannot be appointed from the panel: accounts listed in
    /// <see cref="AdministrationConfiguration.BootstrapAdministratorEmails"/> get the role at start-up.
    /// </summary>
    private async Task PromoteBootstrapAdministratorsAsync(IdentityDbContext dbContext, CancellationToken cancellationToken)
    {
        var emails = options.Value.BootstrapAdministratorEmails
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(_Identity.NormalizeEmail)
            .ToList();
        if (emails.Count == 0)
        {
            return;
        }

        var administrator = await dbContext.Roles.SingleAsync(r => r.Name == UserRoleDictionary.Administrator, cancellationToken);
        var users = await dbContext.Identities
            .Include(u => u.Role)
            .Where(u => emails.Contains(u.Email) && u.EmailConfirmedAt != null && u.RoleId != administrator.Id)
            .ToListAsync(cancellationToken);
        foreach (var user in users)
        {
            user.ChangeRole(administrator, timeProvider.GetUtcNow().UtcDateTime);
            logger.LogWarning("Account {UserId} made an administrator from AdministrationConfiguration.BootstrapAdministratorEmails", user.Id);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
