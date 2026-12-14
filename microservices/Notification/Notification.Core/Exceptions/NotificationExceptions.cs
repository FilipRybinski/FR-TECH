using Shared.Core.Exceptions;

namespace Notification.Core.Exceptions;

/// <summary>The notification does not exist, expired, or the user cannot see it.</summary>
public sealed class NotificationNotFoundException(Guid id) : CustomException($"Notification {id} was not found")
{
    public override int StatusCode => 404;
    public override string Code => "NOT_FOUND";
}

/// <summary>The recipient of an admin message does not exist.</summary>
public sealed class RecipientNotFoundException(Guid id) : CustomException($"User {id} was not found")
{
    public override int StatusCode => 404;
    public override string Code => "NOT_FOUND";
}

public sealed class InvalidCursorException() : CustomException("The cursor is invalid")
{
    public override string Code => "VALIDATION_FAILED";
}

public sealed class InvalidFilterException(string value)
    : CustomException($"Unknown filter '{value}', use all, updates or messages")
{
    public override object[] MessageArgs => [value];
    public override string Code => "VALIDATION_FAILED";
}

/// <summary>Unknown status of the inbox (<c>GET inbox?status=</c>).</summary>
public sealed class InvalidInboxStatusException(string value)
    : CustomException($"Unknown status '{Shorten(value)}', use all or unread")
{
    /// <summary>The rejected value is echoed back to the caller: only its first characters are.</summary>
    public const int MaxEchoedLength = 32;

    public override object[] MessageArgs => [Shorten(value)];
    public override string Code => "VALIDATION_FAILED";

    private static string Shorten(string text) =>
        text.Length <= MaxEchoedLength ? text : text[..MaxEchoedLength] + "…";
}

/// <summary>Unknown tab of "Wysłane" (<c>GET admin/sent?type=</c>).</summary>
public sealed class InvalidSentTypeException(string value)
    : CustomException($"Unknown type '{value}', use update, admin or direct")
{
    public override object[] MessageArgs => [value];
    public override string Code => "VALIDATION_FAILED";
}
