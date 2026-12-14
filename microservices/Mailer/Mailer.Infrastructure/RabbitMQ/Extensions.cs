using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mailer.Infrastructure.DAL.Context;
using Mailer.Infrastructure.RabbitMQ.Consumers;
using Shared.Core.Configuration;
using Shared.Infrastructure;
using Shared.Infrastructure.Access;
using AccessRevocation = Shared.Infrastructure.Access.Extensions;

namespace Mailer.Infrastructure.RabbitMQ;

internal static class Extensions
{
    public static IServiceCollection AddMassTransitRabbitMq(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RabbitMqConfiguration>(configuration.GetRequiredSection(nameof(RabbitMqConfiguration)));
        var rabbitMqConfiguration = configuration.GetOptions<RabbitMqConfiguration>(nameof(RabbitMqConfiguration));
        var accessEndpoint = AccessRevocation.AccessRevocationEndpointName("mailer");
        
        services.AddMassTransit(config =>
        {
            config.AddConsumer<ConfirmationEmailConsumer>();
            config.AddConsumer<ResetPasswordEmailConsumer>();
            config.AddConsumer<NotificationEmailConsumer>();
            config.AddConsumer<AccountNoticeEmailConsumer>();
            config.AddConsumer<CollectionEndReminderEmailConsumer>();
            config.AddAccessRevocationConsumer();

            config.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(rabbitMqConfiguration.Host);
                cfg.ConfigureAccessRevocationEndpoint(context, accessEndpoint);
                cfg.ConfigureEndpoints(context);
            });
            
            config.AddConfigureEndpointsCallback((context, name, cfg) =>
            {
                if (AccessRevocation.IsAccessRevocationEndpoint(name)) return;

                // SMTP servers fail now and then: retry before a message lands in the _error queue.
                cfg.UseMessageRetry(r => r.Intervals(
                    TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)));
                cfg.UseEntityFrameworkOutbox<MailerDbContext>(context);
            });
            
            config.AddEntityFrameworkOutbox<MailerDbContext>(cfg =>
            {
                cfg.QueryDelay = TimeSpan.FromSeconds(10);
                cfg.UsePostgres();
                cfg.UseBusOutbox();
            });
            
        });
        return services;
    }
}
