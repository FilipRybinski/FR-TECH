using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mailer.Core.Abstractions;
using Mailer.Infrastructure.DAL;
using Mailer.Infrastructure.DAL.Repositories;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.RabbitMQ;
using Mailer.Infrastructure.Webhooks;
using Microsoft.Extensions.Options;
using Shared.Infrastructure;
using Shared.Infrastructure.Access;

namespace Mailer.Infrastructure;

public static class Extensions
{
    public static IServiceCollection AddMailerInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMailbox(configuration);
        services.AddPostgres(configuration);
        services.Configure<MailgunWebhookOptions>(configuration.GetSection("MailgunWebhook"));
        services.AddSingleton(provider =>
            new MailgunWebhook(provider.GetRequiredService<IOptions<MailgunWebhookOptions>>(), TimeProvider.System));
        services.AddScoped<IMailgunDeliveries, PostgresMailgunDeliveries>();
        services.AddMassTransitRabbitMq(configuration);
        services.AddSharedInfrastructure(configuration);
        services.AddAccessRevocation();
        return services;
    }
}
