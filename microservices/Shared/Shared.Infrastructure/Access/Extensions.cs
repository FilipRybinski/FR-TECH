using Shared.Infrastructure.Documentation;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Shared.Infrastructure.Access;

/// <summary>
/// Immediate effect of access changes (decision D2). Every service that accepts session tokens (policy
/// <c>External</c>) must opt in with all three calls; otherwise it accepts a stale token until it expires.
/// </summary>
public static class Extensions
{
    private const string EndpointMarker = "-access-";

    /// <summary>Loads recent changes at start-up (from Identity unless the service registered its own <see cref="IAccessChangesSource"/>).</summary>
    public static IServiceCollection AddAccessRevocation(this IServiceCollection services)
    {
        services.TryAddScoped<IAccessChangesSource, IdentityAccessChangesSource>();
        services.AddRuntimeHostedService<AccessStampSeeder>();
        return services;
    }

    /// <summary>Registers the consumer without a shared queue; <see cref="AccessRevocationEndpointName"/> gives each instance its own.</summary>
    public static void AddAccessRevocationConsumer(this IBusRegistrationConfigurator config) =>
        config.AddConsumer<UserAccessChangedConsumer>().ExcludeFromConfigureEndpoints();

    /// <summary>A queue name unique to this instance, e.g. <c>notification-access-host-1a2b…</c>.</summary>
    public static string AccessRevocationEndpointName(string servicePrefix) =>
        $"{servicePrefix}{EndpointMarker}{Environment.MachineName.ToLowerInvariant()}-{Guid.NewGuid():N}";

    /// <summary>True for the per-instance queue: the EF outbox and inbox must not be applied to it.</summary>
    public static bool IsAccessRevocationEndpoint(string endpointName) =>
        endpointName.Contains(EndpointMarker, StringComparison.Ordinal);

    public static void ConfigureAccessRevocationEndpoint(this IRabbitMqBusFactoryConfigurator bus,
        IBusRegistrationContext context, string endpointName) =>
        bus.ReceiveEndpoint(endpointName, endpoint =>
        {
            // Lives as long as the instance; a new instance loads what it missed from Identity.
            endpoint.AutoDelete = true;
            endpoint.Durable = false;
            endpoint.ConfigureConsumer<UserAccessChangedConsumer>(context);
        });

    public static void ConfigureAccessRevocationEndpoint(this IInMemoryBusFactoryConfigurator bus,
        IBusRegistrationContext context, string endpointName) =>
        bus.ReceiveEndpoint(endpointName, endpoint => endpoint.ConfigureConsumer<UserAccessChangedConsumer>(context));
}
