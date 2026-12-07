using MassTransit;
using Shared.Core.Access;

namespace Shared.Infrastructure.Access;

/// <summary>Runs in every instance (own temporary queue), so each instance's registry hears about every change.</summary>
internal sealed class UserAccessChangedConsumer(IAccessStampRegistry registry) : IConsumer<UserAccessChanged>
{
    public Task Consume(ConsumeContext<UserAccessChanged> context)
    {
        registry.Apply(context.Message);
        return Task.CompletedTask;
    }
}
