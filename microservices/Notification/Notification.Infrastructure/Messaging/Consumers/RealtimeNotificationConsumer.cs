using MassTransit;
using Notification.Application.Events;
using Notification.Application.Mapping;
using Notification.Infrastructure.Realtime;
using Shared.Core.Localization;

namespace Notification.Infrastructure.Messaging.Consumers;

/// <summary>
/// Runs in every instance (own temporary queue each), so a notification saved by any instance reaches
/// the SSE connections of all instances. The notification is mapped once per language and sent
/// to that language's group.
/// </summary>
internal sealed class RealtimeNotificationConsumer(NotificationStreams streams)
    : IConsumer<NotificationPublished>, IConsumer<NotificationStateChanged>, IConsumer<NotificationWithdrawn>
{
    public Task Consume(ConsumeContext<NotificationPublished> context)
    {
        var message = context.Message;
        foreach (var language in SupportedLanguages.All)
        {
            Core.DTO.NotificationDto dto;
            using (LanguageScope.Use(language))
            {
                dto = message.Notification.ToDto();
            }

            streams.Publish(language, message.RecipientId, NotificationClientMethods.NotificationCreated, dto);
        }
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<NotificationStateChanged> context)
    {
        // The change has no text: the same payload goes to the user's connections in every language.
        foreach (var language in SupportedLanguages.All)
        {
            streams.Publish(language, context.Message.UserId, NotificationClientMethods.NotificationStateChanged,
                context.Message.Change);
        }
        return Task.CompletedTask;
    }

    public Task Consume(ConsumeContext<NotificationWithdrawn> context)
    {
        // Public notifications reach guests too, so every public group hears about it.
        var dto = new Core.DTO.NotificationWithdrawnDto(context.Message.NotificationId);
        foreach (var language in SupportedLanguages.All)
        {
            streams.Publish(language, null, NotificationClientMethods.NotificationWithdrawn, dto);
        }
        return Task.CompletedTask;
    }
}
