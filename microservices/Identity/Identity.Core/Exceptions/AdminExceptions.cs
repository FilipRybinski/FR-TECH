using System.Globalization;
using Shared.Core.Exceptions;

namespace Identity.Core.Exceptions;

/// <summary>
/// Sign-in or session of a blocked account. <c>blockedUntil</c> null = indefinitely; <c>blockReason</c> only when the
/// administrator chose to show it.
/// </summary>
public sealed class AccountBlockedException(DateTime? blockedUntil, string? blockReason)
    : CustomException("The account is blocked")
{
    public override int StatusCode => 403;
    public override string Code => "ACCOUNT_BLOCKED";
    public override string MessageKey => blockedUntil is null ? "AccountBlocked" : "AccountBlockedUntil";
    public override object[] MessageArgs => blockedUntil is { } until ? [until.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"] : [];

    public override IReadOnlyDictionary<string, object?> Details => new Dictionary<string, object?>
    {
        ["blockedUntil"] = blockedUntil is { } until ? DateTime.SpecifyKind(until, DateTimeKind.Utc) : null,
        ["blockReason"] = blockReason,
    };
}

/// <summary>The account the administrator works on does not exist (or was removed for good).</summary>
public sealed class AdminUserNotFoundException(Guid id) : CustomException($"User {id} was not found")
{
    public override int StatusCode => 404;
    public override string Code => "USER_NOT_FOUND";
    public override string MessageKey => "UserNotFound";
}

/// <summary>An administrator cannot change their own role, block or delete themselves.</summary>
public sealed class CannotModifyYourselfException() : CustomException("You cannot do this to your own account")
{
    public override int StatusCode => 409;
    public override string Code => "CANNOT_MODIFY_YOURSELF";
}

/// <summary>The change would leave no active administrator.</summary>
public sealed class LastAdministratorException() : CustomException("The last active administrator cannot lose access")
{
    public override int StatusCode => 409;
    public override string Code => "LAST_ADMINISTRATOR";
}

public sealed class EmailAlreadyConfirmedException() : CustomException("The e-mail address is already confirmed")
{
    public override int StatusCode => 409;
    public override string Code => "EMAIL_ALREADY_CONFIRMED";
}

/// <summary>A new confirmation link was sent less than the cooldown ago.</summary>
public sealed class ConfirmationThrottledException(TimeSpan retryAfter) : CustomException("A confirmation link was sent recently")
{
    public override int StatusCode => 429;
    public override string Code => "TOO_MANY_ATTEMPTS";
    public override string MessageKey => "ConfirmationThrottled";
    public override TimeSpan? RetryAfter => retryAfter;
}

/// <summary>The account is deleted: only restoring it is possible.</summary>
public sealed class UserDeletedException() : CustomException("The account is deleted")
{
    public override int StatusCode => 409;
    public override string Code => "USER_DELETED";
}

public sealed class InvalidAdminCursorException() : CustomException("The cursor is invalid")
{
    public override string Code => "VALIDATION_FAILED";
    public override string MessageKey => "InvalidCursor";
}

/// <summary>An unknown value of a list filter in the query string (<c>status</c>, <c>role</c>).</summary>
public sealed class InvalidAdminFilterException(string parameter, string value)
    : CustomException($"Unknown value '{value}' of '{parameter}'")
{
    public override string Code => "VALIDATION_FAILED";
    public override string MessageKey => "InvalidFilter";
    public override object[] MessageArgs => [parameter];
}
