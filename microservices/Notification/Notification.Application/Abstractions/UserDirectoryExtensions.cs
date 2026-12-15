using Microsoft.Extensions.Logging;

namespace Notification.Application.Abstractions;

public static class UserDirectoryExtensions
{
    /// <summary>
    /// The e-mail address of the administrator for the history of admin sends. Best effort: without Identity the message still goes out,
    /// the history then shows no author.
    /// </summary>
    public static async Task<string?> TryGetAuthorEmailAsync(this IUserDirectory directory, Guid userId, ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            return await directory.FindAsync(userId, cancellationToken) is { } user ? user.Email : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "E-mail of the author {UserId} could not be read", userId);
            return null;
        }
    }
}
