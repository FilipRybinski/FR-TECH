using Mailer.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Notification.Application.Abstractions;
using Notification.Application.Mapping;
using Notification.Core.Configuration;
using Notification.Core.DTO;
using Notification.Core.Repositories;
using Notification.Core.Resources;
using Shared.Core.Localization;

namespace Notification.Application.Services;

/// <summary>
/// E-mail about a personal notification (template <c>notification</c> in Mailer), sent through RabbitMQ.
/// Only when the recipient allows it, and at most once per <see cref="NotificationConfiguration.EmailInterval"/>:
/// later notifications in that time are only in the app. A message an administrator wrote to one person is not held back by
/// that interval (<c>bypassInterval</c>), but the person's own switch for notification e-mails still applies.
/// </summary>
public sealed class NotificationEmailService(
    INotificationRepository repository,
    IIntegrationEventPublisher publisher,
    IUserDirectory userDirectory,
    IOptions<NotificationConfiguration> options,
    TimeProvider timeProvider,
    ILogger<NotificationEmailService> logger)
{
    /// <returns>True when the e-mail was queued.</returns>
    public async Task<bool> TrySendAsync(DirectoryUser recipient, NotificationView view,
        CancellationToken cancellationToken, bool bypassInterval = false)
    {
        if (!recipient.EmailNotifications)
        {
            return false;
        }

        var configuration = options.Value;
        if (string.IsNullOrWhiteSpace(configuration.FrontendBaseUrl))
        {
            logger.LogWarning("NotificationConfiguration.FrontendBaseUrl is not set, notification e-mails are disabled");
            return false;
        }

        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            if (!bypassInterval
                && !await repository.TryClaimEmailSlotAsync(recipient.Id, now, configuration.EmailInterval, cancellationToken))
            {
                logger.LogDebug("Notification e-mail to {UserId} throttled", recipient.Id);
                return false;
            }

            // Label and button in the recipient's language, not the sender's.
            var language = SupportedLanguages.Normalize(recipient.Language);
            NotificationDto notification;
            string ctaLabel;
            using (LanguageScope.Use(language))
            {
                notification = view.ToDto();
                ctaLabel = NotificationMessages.Email_ViewNotification;
            }

            // A one-click link that works without signing in; the settings page is the fallback
            // when Identity cannot make one (the e-mail still goes out).
            var unsubscribeUrl = await TryCreateUnsubscribeUrlAsync(recipient.Id, cancellationToken)
                                 ?? AppUrl(configuration, configuration.SettingsPath);

            await publisher.PublishAsync(new NotificationEmail(
                notification.Id,
                recipient.Email,
                notification.Label,
                notification.Title,
                notification.Text,
                CtaUrl(configuration, notification.Link),
                ctaLabel,
                Preheader: notification.Title,
                UnsubscribeUrl: unsubscribeUrl,
                Language: language), cancellationToken);
            await repository.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The notification itself is saved and pushed; a failed e-mail must not fail the request.
            logger.LogError(exception, "Notification e-mail for {NotificationId} could not be queued", view.Id);
            return false;
        }
    }

    private async Task<string?> TryCreateUnsubscribeUrlAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            return await userDirectory.CreateUnsubscribeUrlAsync(userId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unsubscribe link for {UserId} could not be created, linking the settings page", userId);
            return null;
        }
    }

    internal static string CtaUrl(NotificationConfiguration configuration, string? link)
    {
        // Only an https URL is used as it is. On Linux "/app/..." also parses as an absolute file:// URI, so an app path
        // must not reach Uri.TryCreate as absolute.
        if (link is not null && !link.StartsWith('/')
            && Uri.TryCreate(link, UriKind.Absolute, out var absolute) && absolute.Scheme == Uri.UriSchemeHttps)
        {
            return absolute.ToString();
        }

        return AppUrl(configuration, link ?? configuration.MessagesPath);
    }

    private static string AppUrl(NotificationConfiguration configuration, string path) =>
        configuration.FrontendBaseUrl.TrimEnd('/') + "/" + path.TrimStart('/');
}
